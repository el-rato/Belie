# Third-party notices

Belie's graphics-card transitions (the Warp, Break up, Sand and Studio families on **Settings → Transitions**) follow these MIT-licensed projects. They were rewritten for Direct3D, and some were changed to use the wallpaper's own colors. The shaders are in `Engine/Gpu/Shaders`.

## skwd-paper

The Sand and Studio transitions, and several Warp and Break up ones, are ported from https://github.com/liixini/skwd-paper.

```
MIT License

Copyright (c) 2025-2026 liixini

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## skwd-wall

The wallpaper switcher's Fan, Slices, Depth and Sandy layouts follow the selector modes of https://github.com/liixini/skwd-wall, MIT License, Copyright (c) 2025-2026 liixini, under the same terms as above.

## gl-transitions

Crosswarp, Morph, Zoom blur, Ripple, Push, Mosaic tumble and Pixel wave come from GLSL transitions in https://github.com/gl-transitions/gl-transitions, by way of skwd-paper. Each of those transitions is MIT-licensed by its own author, as named in the gl-transitions repository, under the same terms as above.

## three.js

The Studio scenes' lighting follows the physically based shading of https://github.com/mrdoob/three.js, MIT License, Copyright © 2010-2026 three.js authors, under the same terms as above. Its environment image is replaced by a small sky drawn in the shader.
