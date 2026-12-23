# Генерирует иконки приложения (app.ico, tray-active.ico, tray-paused.ico) в src\ChatScripts.App\Assets.
# Запуск: powershell -NoProfile -ExecutionPolicy Bypass -File build\make-icons.ps1
$ErrorActionPreference = 'Stop'
$assets = Join-Path $PSScriptRoot '..\src\ChatScripts.App\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class IconMaker
{
    static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Bitmap Draw(int size, Color top, Color bottom, Color dots)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float s = size;
            var bg = new RectangleF(0.5f, 0.5f, s - 1f, s - 1f);
            using (var path = RoundRect(bg, s * 0.22f))
            using (var brush = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), top, bottom))
                g.FillPath(brush, path);

            // Облачко сообщения с хвостиком.
            var body = new RectangleF(s * 0.18f, s * 0.22f, s * 0.64f, s * 0.46f);
            using (var bubble = RoundRect(body, s * 0.13f))
            {
                var tail = new GraphicsPath();
                tail.AddPolygon(new[] {
                    new PointF(s * 0.30f, body.Bottom - s * 0.04f),
                    new PointF(s * 0.26f, s * 0.84f),
                    new PointF(s * 0.47f, body.Bottom - s * 0.04f) });
                using (var white = new SolidBrush(Color.FromArgb(255, 255, 255, 255)))
                {
                    g.FillPath(white, bubble);
                    g.FillPath(white, tail);
                }
            }

            // Три точки «печатает...»; на 16px — крупнее.
            float r = size <= 20 ? s * 0.085f : s * 0.06f;
            float cy = body.Y + body.Height / 2f;
            using (var dot = new SolidBrush(dots))
            {
                foreach (var cx in new[] { 0.35f, 0.50f, 0.65f })
                    g.FillEllipse(dot, s * cx - r, cy - r, r * 2, r * 2);
            }
        }
        return bmp;
    }

    static byte[] ToDib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    bw.Write(c.B); bw.Write(c.G); bw.Write(c.R); bw.Write(c.A);
                }
            int maskStride = ((w + 31) / 32) * 4;
            bw.Write(new byte[maskStride * h]);
            return ms.ToArray();
        }
    }

    public static void Save(string path, Color top, Color bottom, Color dots)
    {
        var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 256 };
        var images = new List<byte[]>();
        foreach (var size in sizes)
        {
            using (var bmp = Draw(size, top, bottom, dots))
            {
                if (size >= 256)
                {
                    using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); images.Add(ms.ToArray()); }
                }
                else images.Add(ToDib(bmp));
            }
        }
        using (var fs = File.Create(path))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                bw.Write((byte)(sz >= 256 ? 0 : sz)); bw.Write((byte)(sz >= 256 ? 0 : sz));
                bw.Write((byte)0); bw.Write((byte)0); bw.Write((short)1); bw.Write((short)32);
                bw.Write(images[i].Length); bw.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) bw.Write(img);
        }
    }
}
"@

$violetTop = [System.Drawing.Color]::FromArgb(255, 0x9B, 0x82, 0xEC)
$violetBottom = [System.Drawing.Color]::FromArgb(255, 0x6C, 0x4F, 0xD0)
$violetDots = [System.Drawing.Color]::FromArgb(255, 0x7C, 0x5C, 0xD6)
$greyTop = [System.Drawing.Color]::FromArgb(255, 0xA8, 0xA4, 0xB6)
$greyBottom = [System.Drawing.Color]::FromArgb(255, 0x7E, 0x7A, 0x8C)
$greyDots = [System.Drawing.Color]::FromArgb(255, 0x8A, 0x86, 0x98)

[IconMaker]::Save((Join-Path $assets 'app.ico'), $violetTop, $violetBottom, $violetDots)
[IconMaker]::Save((Join-Path $assets 'tray-active.ico'), $violetTop, $violetBottom, $violetDots)
[IconMaker]::Save((Join-Path $assets 'tray-paused.ico'), $greyTop, $greyBottom, $greyDots)

# Превью для проверки внешнего вида.
$preview = [IconMaker]::Draw(256, $violetTop, $violetBottom, $violetDots)
$preview.Save((Join-Path $PSScriptRoot 'icon-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$preview.Dispose()
Write-Host "Icons written to $assets"
