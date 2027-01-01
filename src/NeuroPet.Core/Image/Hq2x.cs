/*
 * Copyright © 2003 Maxim Stepin (maxst@hiend3d.com)
 *
 * Copyright © 2010 Cameron Zemek (grom@zeminvaders.net)
 *
 * Copyright © 2011 Tamme Schichler (tamme.schichler@googlemail.com)

 * Copyright © 2012 A. Eduardo García (arcnorj@gmail.com)
 *
 * This file is part of hqx-java.
 *
 * hqx-java is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Lesser General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * hqx-java is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public License
 * along with hqx-java. If not, see <http://www.gnu.org/licenses/>.
 */

// C# adaptation for Evil Pet, 2026-12-31. Source: NeuroPet 72de5b6, source/engine/src/hqx.
// One corner table serves all rotations. Color conversion is per frame instead of a 64 MiB lookup.
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NeuroPet.Core.Image;

public static class Hq2x
{
    // Bits compare the center with NW, N, NE, W, E, SW, S, SE in that order.
    private static ReadOnlySpan<byte> CornerRules =>
    [
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4,  5,  6,  3,  4,  7,  8,
         0,  0,  1,  9,  0,  0,  1,  9,  3,  4,  6,  6,  3,  4, 10,  6,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4,  7,  8,  3,  4, 11, 12,
         0,  0,  1,  9,  0,  0,  1,  9,  3,  4, 11,  6,  3,  4, 10, 12,
         0,  0,  1,  2,  0,  0,  1,  2,  3, 13,  6,  6,  3, 13, 11,  6,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 11,  6,  3,  4, 11,  6,
         0,  0,  1,  2,  0,  0,  1,  2,  3, 13, 10,  6,  3, 13, 10, 12,
         0,  0,  1,  2,  0,  0,  1,  9,  3,  4, 11,  6,  3, 13, 10, 12,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4,  5,  6,  3,  4,  7,  8,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 11,  6,  3,  4, 11,  6,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4,  7,  8,  3,  4, 11, 12,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 11,  8,  3,  4, 10, 12,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 11,  6,  3,  4, 11,  8,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 11,  6,  3,  4, 10,  6,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 11,  6,  3,  4, 10, 12,
         0,  0,  1,  2,  0,  0,  1,  2,  3,  4, 10,  6,  3,  4, 10, 12,
    ];

    private static int Rotate(int p) =>
        (p & 4) >> 2 | (p & 16) >> 3 | (p & 128) >> 5 | (p & 2) << 2 |
        (p & 64) >> 2 | (p & 1) << 5 | (p & 8) << 3 | (p & 32) << 2;

    private static int Yuv(int color)
    {
        int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
        int y = (int)(.299 * r + .587 * g + .114 * b);
        int u = (int)(-.169 * r - .331 * g + .500 * b) + 128;
        int v = (int)(.500 * r - .419 * g - .081 * b) + 128;
        return (color & unchecked((int)0xff000000)) | y << 16 | u << 8 | v;
    }

    private static bool Diff(int a, int b) => a != b && ((a >> 24) != (b >> 24) ||
        Math.Abs((a & 0xff0000) - (b & 0xff0000)) > (48 << 16) ||
        Math.Abs((a & 0xff00) - (b & 0xff00)) > (7 << 8) || Math.Abs((a & 255) - (b & 255)) > 6);

    private static int Blend(int a, int b, int c, int x, int y, int z, int shift)
    {
        const int rb = 0xff00ff, g = 0xff00, alpha = unchecked((int)0xff000000);
        return (((a & rb)*x + (b & rb)*y + (c & rb)*z) >> shift & rb) |
            (((a & g)*x + (b & g)*y + (c & g)*z) >> shift & g) |
            ((((a & alpha) >> shift)*x + ((b & alpha) >> shift)*y + ((c & alpha) >> shift)*z) & alpha);
    }

    private static int Corner(int mask, int center, int diagonal, int left, int top, bool edge, bool next, bool prev) =>
        CornerRules[mask] switch
        {
            0 => Blend(center, left, top, 2,1,1,2),
            1 => Blend(center, diagonal, left, 2,1,1,2),
            2 => Blend(center, left, 0, 3,1,0,2),
            3 => Blend(center, diagonal, top, 2,1,1,2),
            4 => Blend(center, top, 0, 3,1,0,2),
            5 => edge ? Blend(center, diagonal, 0, 3,1,0,2) : Blend(center, left, top, 2,1,1,2),
            6 => edge ? center : Blend(center, left, top, 2,1,1,2),
            7 => edge ? Blend(center, diagonal, 0, 3,1,0,2) : Blend(center, left, top, 2,3,3,3),
            8 => edge ? center : Blend(center, left, top, 2,3,3,3),
            9 => next ? Blend(center, left, 0, 3,1,0,2) : Blend(center, top, left, 5,2,1,3),
            10 => Blend(center, diagonal, 0, 3,1,0,2),
            11 => edge ? Blend(center, diagonal, 0, 3,1,0,2) : Blend(center, left, top, 6,1,1,3),
            12 => edge ? center : Blend(center, left, top, 14,1,1,4),
            13 => prev ? Blend(center, top, 0, 3,1,0,2) : Blend(center, left, top, 5,2,1,3),
            _ => center
        };

    public static int[] Scale(int[] pixels, int width, int height) => Scale(pixels, width, height, true);

    public static int[] Scale(int[] pixels, int width, int height, bool colorEdges)
    {
        if (width <= 0 || height <= 0 || (long)width * height != pixels.Length) throw new ArgumentException("Invalid dimensions.");
        var output = new int[checked(pixels.Length * 4)];
        var yuv = colorEdges ? Array.ConvertAll(pixels, Yuv) : Array.ConvertAll(pixels, c => c & unchecked((int)0xff000000));
        int stride = 2 * width;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * width + x, j = 2 * (y * stride + x);
            int left = x == 0 ? 0 : -1, right = x == width - 1 ? 0 : 1;
            int n = y == 0 ? i : i - width, s = y == height - 1 ? i : i + width;
            int w = i + left, e = i + right, v = yuv[i], c = pixels[i];
            int p = (Diff(v,yuv[n+left]) ? 1 : 0) | (Diff(v,yuv[n]) ? 2 : 0) |
                (Diff(v,yuv[n+right]) ? 4 : 0) | (Diff(v,yuv[w]) ? 8 : 0) |
                (Diff(v,yuv[e]) ? 16 : 0) | (Diff(v,yuv[s+left]) ? 32 : 0) |
                (Diff(v,yuv[s]) ? 64 : 0) | (Diff(v,yuv[s+right]) ? 128 : 0);
            bool nw = Diff(yuv[w],yuv[n]), ne = Diff(yuv[n],yuv[e]), se = Diff(yuv[e],yuv[s]), sw = Diff(yuv[s],yuv[w]);
            output[j] = Corner(p, c, pixels[n+left], pixels[w], pixels[n], nw, ne, sw);
            output[j+1] = Corner(p = Rotate(p), c, pixels[n+right], pixels[n], pixels[e], ne, se, nw);
            output[j+stride+1] = Corner(p = Rotate(p), c, pixels[s+right], pixels[e], pixels[s], se, sw, ne);
            output[j+stride] = Corner(Rotate(p), c, pixels[s+left], pixels[s], pixels[w], sw, nw, se);
        }
        return output;
    }

    public static BitmapSource Render(BitmapSource source)
    {
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new int[checked(width * height)];
        var input = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        input.CopyPixels(pixels, width * 4, 0);
        var result = BitmapSource.Create(2*width, 2*height, 96, 96, PixelFormats.Bgra32, null,
            Scale(pixels, width, height), 8*width);
        result.Freeze();
        return result;
    }
}
