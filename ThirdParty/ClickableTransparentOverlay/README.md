# ClickableTransparentOverlay

This directory contains the library source from [ClickableTransparentOverlay 11.1.0](https://github.com/zaafar/ClickableTransparentOverlay/tree/297f3d4f07868f1dd221ed0b6276f77bef5e9bc5/ClickableTransparentOverlay), distributed under the [Apache License 2.0](LICENSE).

The upstream package exposes ImageSharp types in its texture API. GameHelper builds this copy to use SkiaSharp for PNG, WebP and generated map textures. The project targets the same Windows runtime as GameHelper and stages the license notices with the application.

When updating upstream, preserve the changes in Overlay.cs and ImGuiRenderer.cs. File loading requests straight-alpha RGBA8888 data. The in-memory overload expects an SKBitmap with the same layout. Direct3D copies the pixels during upload, so callers can dispose of the bitmap when the call returns.

Verify changes with a full solution build, then check Radar map borders, the icon atlas and PlayerBuffBar WebP icons.
