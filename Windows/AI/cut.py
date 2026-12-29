"""Read one photo from stdin and return a transparent PNG on stdout."""
import io
import sys
import numpy as np
import onnxruntime as ort
from PIL import Image, ImageChops

im = Image.open(io.BytesIO(sys.stdin.buffer.read())).convert("RGBA")
x = np.asarray(im.convert("RGB").resize((320, 320), Image.Resampling.LANCZOS), dtype=np.float32)
x /= max(1, float(x.max()))
x -= [.485, .456, .406]
x /= [.229, .224, .225]
opts = ort.SessionOptions()
opts.intra_op_num_threads = 2
session = ort.InferenceSession("u2net_human_seg.onnx", opts, providers=["CPUExecutionProvider"])
mask = session.run([session.get_outputs()[0].name], {session.get_inputs()[0].name: x.transpose(2, 0, 1)[None]})[0][0, 0]
if not np.isfinite(mask).all() or mask.max() < .1:
    sys.exit(2)
mask = np.clip((mask - .04) / .92, 0, 1)
alpha = Image.fromarray((mask * 255).astype("uint8")).resize(im.size, Image.Resampling.LANCZOS)
alpha = ImageChops.multiply(alpha, im.getchannel("A"))
bounds = alpha.point(lambda a: 255 if a > 8 else 0).getbbox()
if not bounds:
    sys.exit(2)
im.putalpha(alpha)
im.crop(bounds).save(sys.stdout.buffer, "PNG", compress_level=1)
