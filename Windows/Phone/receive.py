"""Single-session, upload-only receiver. stdin is owned by the editor."""
import base64
import io
import ipaddress
import os
from pathlib import Path
import secrets
import sys
import threading
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import segno
from PIL import Image, ImageOps

LIMIT = 12 * 1024 * 1024
PAGE = (HERE / 'index.html').read_bytes()

def store(data, folder):
    with Image.open(io.BytesIO(data), formats=['JPEG','PNG']) as src:
        if src.width * src.height > 20000000 or min(src.size) < 2:
            raise ValueError()
        src.thumbnail((2400,2400))
        image = ImageOps.exif_transpose(src).convert('RGB')
    folder.mkdir(exist_ok=True)
    name = datetime.now().strftime('%Y%m%d-%H%M%S-') + secrets.token_hex(6)
    temp = folder / (name + '.part')
    try:
        image.save(temp, 'JPEG', quality=94, exif=b'')
        os.replace(temp,folder / (name + '.jpg'))
    finally:
        temp.unlink(missing_ok=True)

class Receiver(ThreadingHTTPServer):
    request_queue_size = 8
    def __init__(self, address, folder):
        self.slots = threading.BoundedSemaphore(6)
        self.writer = threading.Lock()
        self.token = secrets.token_urlsafe(24)
        self.folder = folder
        super().__init__((address,0), Handler)
        self.host = '%s:%d' % self.server_address

    def process_request(self, request, client_address):
        if not self.slots.acquire(False):
            self.shutdown_request(request)
            return
        super().process_request(request,client_address)

    def process_request_thread(self, request, client_address):
        try:
            super().process_request_thread(request,client_address)
        finally:
            self.slots.release()

class Handler(BaseHTTPRequestHandler):
    timeout = 20
    def log_message(self,*args):
        pass

    def reply(self,code,body=b''):
        self.send_response(code)
        self.send_header('Content-Type','text/html; charset=utf-8')
        self.send_header('Content-Length',str(len(body)))
        self.send_header('Cache-Control','no-store')
        self.send_header('Referrer-Policy','no-referrer')
        self.send_header('X-Content-Type-Options','nosniff')
        self.send_header('Content-Security-Policy',"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src blob:; connect-src 'self'; frame-ancestors 'none'")
        self.end_headers()
        if body:
            self.wfile.write(body)

    def do_GET(self):
        if self.path != '/' or self.headers.get('Host') != self.server.host:
            return self.reply(404)
        self.reply(200,PAGE)

    def do_POST(self):
        if (self.path != '/photo' or self.headers.get('Host') != self.server.host
            or self.headers.get('Origin','http://' + self.server.host) != 'http://' + self.server.host
            or not secrets.compare_digest(self.headers.get('X-Session','').encode(),self.server.token.encode())):
            return self.reply(403)
        length = self.headers.get('Content-Length','')
        if not length.isascii() or not length.isdigit() or len(length)>8 or not 0<int(length)<=LIMIT:
            return self.reply(413)
        if not self.server.writer.acquire(False):
            return self.reply(429)
        try:
            try:
                self.server.folder.mkdir(exist_ok=True)
                with (self.server.folder / '.upload.lock').open('ab'):
                    raw = self.rfile.read(int(length))
                    if len(raw)!=int(length):
                        return self.reply(400)
                    store(raw,self.server.folder)
            except (ValueError, SyntaxError, Image.DecompressionBombError):
                return self.reply(422)
            except OSError as exc:
                return self.reply(507 if exc.errno else 422)
            self.reply(201)
        finally:
            self.server.writer.release()

def main():
    address = ipaddress.IPv4Address(sys.argv[1])
    if not address.is_private or address.is_unspecified:
        raise ValueError('Private network required')
    with Receiver(str(address),HERE.parent / 'Photos') as server:
        buf = io.BytesIO()
        segno.make_qr('http://'+server.host+'/#'+server.token,error='m').save(buf,kind='png',scale=8)
        print(base64.b64encode(buf.getvalue()).decode('ascii'),flush=True)
        listener = threading.Thread(target=server.serve_forever, args=(0.1,))
        listener.start()
        try:
            sys.stdin.buffer.read(1)  # EOF also closes the listener if the editor crashes.
        finally:
            server.shutdown()
            listener.join()

if __name__ == '__main__':
    main()
