# Мастерская коллажа

Автономная версия Windows: запустите `Windows\Collage.exe`. Инструкция
пользователя и настройки размеров находятся в `Windows\README.txt`.
Для переноса на другой компьютер скопируйте всю папку Windows.

## Исходники и сборка

- `Helper/CollageEditor.cs` — интерфейс Windows, шаблоны, редактирование и каталоги.
- `Helper/CollageModel.cs` — загрузка JSON и изображений, физические координаты композиции и её отрисовка.
- `Helper/CollagePrinting.cs` — проверка драйвера, формата листа, очереди и печать.
- `Windows/config.json` — три редактируемых шаблона.
- `Windows/Backgrounds` и `Windows/Stickers` — внешние изображения.
- `Build.cmd` — сборка автономного EXE и старого помощника печати Unity.
- `Test.cmd` — проверка старого редактора, нового редактора, конфигурации и печатного макета без отправки задания принтеру.

Для сборки и запуска требуется .NET Framework 4.8. Build.cmd сохраняет
текущий конфиг и каталоги изображений.

## Прежняя Unity-версия

В проекте оставлен старый Unity-редактор (Unity 6000.3.6f1).
`Assets/Studio.cs`, `Assets/CollageApp.cs`,
`Helper/Windows.cs` и `Assets/StreamingAssets/Collage.exe`
относятся к прежнему макету A6. В Unity он запускается через Play
или Studio / Build Windows. Новая автономная Windows-версия
использует собственные исходники из раздела выше.

## Перенос через Git

Перед клонированием установите Git LFS и выполните `git lfs install`.
Если репозиторий уже склонирован, выполните в нём `git lfs pull`.
Для вырезания человека нужен полный файл `Windows/AI/u2net_human_seg.onnx` (175 997 641 байт).
`Helper/PhotoActions.cs` запускает `Windows/AI/cut.py` через встроенный Python.
Содержимое `Windows/Photos` остаётся локальным. Готовая сборка для Windows x64 находится в `Windows`.
