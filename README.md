# image-averaging-merge-tool

A small Windows program that merges several images without the result turning into a muddy brown average.

## Build and run

Double-click `build.bat`, then run `ImageMerge.exe`. It uses the C# compiler and .NET Framework that come with Windows.

## Use

Add two or more images (or drag them in), press **Merge**, then **Save result**.

| Style | Result |
|---|---|
| Vivid blend | All images layered, with colour and contrast restored |
| Detail fusion | Keeps the sharpest edges and textures |
| Soft patchwork | Each area comes mostly from one image; **Shuffle** changes the layout |
| Plain average | Ordinary pixel average, for comparison |

The first image sets the output shape. The longest side is capped at 2000 px by default.

## Status

Built and tried on Linux with Mono. Not yet run on real Windows, and Save and drag-and-drop have not been clicked through.
