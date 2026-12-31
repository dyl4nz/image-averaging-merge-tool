# image-averaging-merge-tool

Merges photos and videos without the result turning into a muddy brown average. It runs on your Windows PC and you use it in a browser, on the PC or on your phone.

## Set up

1. Double-click `build.bat` to make `ImageMerge.exe`. It uses the C# compiler that comes with Windows.
2. For video, double-click `get-ffmpeg.bat` (installs [FFmpeg](https://ffmpeg.org) with winget).
3. Run `ImageMerge.exe` and keep its small window open. Your browser opens by itself.

## Use it from your phone

Press **Use on phone** and scan the QR code. The phone must be on the same Wi-Fi as the PC. When Windows Firewall asks, allow access on **private** networks, and check your Wi-Fi is set to private.

- Files are uploaded to the PC, processed there, and downloaded back with **Download**.
- Phones need the 8-digit access code (the QR code includes it). The connection is plain HTTP, so use it only on a network you trust. Do not forward the port to the internet; for use away from home, a private VPN such as Tailscale is the safer route.
- Results are kept in `Pictures\ImageMerge` on the PC. Uploads are cleared when the app next starts.

## Layers

The first layer is the base: it sets the shape of the result. If any layer is a video you get an MP4. A video base sets its length, otherwise the longest video overlay does. Shorter videos loop. Each layer has a strength slider.

## Styles

Vivid blend, Detail fusion, Soft patchwork, Stripes, Rings, Plain average, Long exposure, Median, Light trails, Shadows, Glow and Standout.

In videos, Soft patchwork changes shape, Stripes slide sideways and Rings spread outwards. **Movement during the video** sets the speed or keeps them still.

## Code

- `src/Engine.cs`, `src/Modes.cs`: the blending styles
- `src/Media.cs`, `src/Jobs.cs`: files, FFmpeg and rendering
- `src/Server.cs`, `src/Program.cs`: web server and launcher window
- `web/`: the interface. `qrcode.js` is [qrcode-generator](https://github.com/kazuhikoarase/qrcode-generator) by Kazuhiko Arase, MIT licence.

## Status

Tested on Linux with Mono and FFmpeg, in desktop and phone-sized Chromium. Not yet tried on real Windows or a real phone.

## The phone version (`artifact/`)

A standalone web page that needs no PC: the merging runs on the phone's graphics chip (WebGL2).
It has the twelve blend styles plus an effect lab (pixel swap, time warp, displace, ghost detail,
repaint, living mosaic, flow smear) driven by brightness, colour, edges, movement, sound or maths
patterns, sliders for all of it, and a Surprise me button.

- `engine.js`: the shaders and the per-frame pipeline.
- `app.js`: layers, sliders, preview, photo and MP4 output.
- `index.html`: the page.

Tested only in simulated-phone Chromium with software graphics, not on a real phone or Safari.
