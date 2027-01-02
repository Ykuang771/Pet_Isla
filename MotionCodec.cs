using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IslaDesktop
{
    internal sealed class MotionClipFrame
    {
        public readonly byte[] Pixels;
        public readonly int Width, Height;
        public readonly Rect Bounds;
        public MotionClipFrame(byte[] pixels, int width, int height, Rect bounds)
        {
            Pixels = pixels; Width = width; Height = height; Bounds = bounds;
        }
    }

    internal sealed class BoundedStream : Stream
    {
        private readonly Stream inner;
        private readonly long endPos;
        private readonly bool leaveOpen;
        private long remaining;
        private bool disposed;

        public BoundedStream(Stream inner, int length, bool leaveOpen)
        {
            this.inner = inner;
            this.remaining = length;
            this.endPos = inner.Position + length;
            this.leaveOpen = leaveOpen;
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (remaining <= 0) return 0;
            if (count > remaining) count = (int)remaining;
            int n = inner.Read(buffer, offset, count);
            remaining -= n;
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposed)
            {
                disposed = true;
                if (disposing)
                {
                    if (leaveOpen) { if (inner.CanSeek) inner.Position = endPos; }
                    else inner.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class MotionPack
    {
        private const uint PackMagic = 0x4B504149; // "IAPK"
        private readonly string resourceName;
        private readonly Dictionary<string, Entry> index;

        private struct Entry
        {
            public long Offset;
            public int Length;
        }

        private MotionPack(string resourceName, Dictionary<string, Entry> index)
        {
            this.resourceName = resourceName;
            this.index = index;
        }

        public IEnumerable<string> Names { get { return index.Keys; } }
        public bool Contains(string name) { return index.ContainsKey(name); }
        public int EntryLength(string name) { return index[name].Length; }

        public byte[] ReadRange(string name, int subOffset, int subLength)
        {
            Entry e;
            if (!index.TryGetValue(name, out e)) throw new InvalidDataException("Missing pack entry: " + name);
            if (subOffset < 0 || subLength < 0 || subOffset + subLength > e.Length)
                throw new InvalidDataException("Range out of bounds for " + name);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (s == null) throw new InvalidDataException("Missing resource: " + resourceName);
                s.Position = e.Offset + subOffset;
                var buf = new byte[subLength];
                int r = 0;
                while (r < subLength)
                {
                    int n = s.Read(buf, r, subLength - r);
                    if (n <= 0) throw new EndOfStreamException(name);
                    r += n;
                }
                return buf;
            }
        }

        public Stream OpenEntryStream(string name, out int length)
        {
            Entry e;
            if (!index.TryGetValue(name, out e)) throw new InvalidDataException("Missing pack entry: " + name);
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (s == null) throw new InvalidDataException("Missing resource: " + resourceName);
            s.Position = e.Offset;
            length = e.Length;
            return s;
        }

        public Stream OpenEntrySubStream(string name, int subOffset, int subLength)
        {
            Entry e;
            if (!index.TryGetValue(name, out e)) throw new InvalidDataException("Missing pack entry: " + name);
            if (subOffset < 0 || subLength < 0 || subOffset + subLength > e.Length)
                throw new InvalidDataException("Range out of bounds for " + name);
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (s == null) throw new InvalidDataException("Missing resource: " + resourceName);
            s.Position = e.Offset + subOffset;
            return new BoundedStream(s, subLength, false);
        }

        public byte[] Read(string name)
        {
            Entry e;
            if (!index.TryGetValue(name, out e)) throw new InvalidDataException("Missing pack entry: " + name);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (s == null) throw new InvalidDataException("Missing resource: " + resourceName);
                s.Position = e.Offset;
                var buf = new byte[e.Length];
                int r = 0;
                while (r < e.Length)
                {
                    int n = s.Read(buf, r, e.Length - r);
                    if (n <= 0) throw new EndOfStreamException(name);
                    r += n;
                }
                return buf;
            }
        }

        public static MotionPack Open(string resourceName)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (s == null) throw new InvalidDataException("Missing resource: " + resourceName);
                using (var br = new BinaryReader(s))
                {
                    if (br.ReadUInt32() != PackMagic) throw new InvalidDataException("Bad pack magic");
                    byte ver = br.ReadByte();
                    if (ver != 1) throw new InvalidDataException("Unsupported pack version " + ver);
                    int count = br.ReadInt32();
                    var index = new Dictionary<string, Entry>(count, StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        string name = br.ReadString();
                        long offset = br.ReadInt64();
                        int length = br.ReadInt32();
                        index.Add(name, new Entry { Offset = offset, Length = length });
                    }
                    return new MotionPack(resourceName, index);
                }
            }
        }

#if BAKE
        public static void Write(string path, List<KeyValuePair<string, byte[]>> entries)
        {
            long headerSize;
            using (var tmp = new MemoryStream())
            using (var bw = new BinaryWriter(tmp))
            {
                bw.Write(PackMagic);
                bw.Write((byte)1);
                bw.Write(entries.Count);
                foreach (var kv in entries)
                {
                    bw.Write(kv.Key);
                    bw.Write((long)0);
                    bw.Write(kv.Value.Length);
                }
                bw.Flush();
                headerSize = tmp.Length;
            }
            using (var fs = File.Create(path))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(PackMagic);
                bw.Write((byte)1);
                bw.Write(entries.Count);
                long offset = headerSize;
                foreach (var kv in entries)
                {
                    bw.Write(kv.Key);
                    bw.Write(offset);
                    bw.Write(kv.Value.Length);
                    offset += kv.Value.Length;
                }
                foreach (var kv in entries)
                    bw.Write(kv.Value);
            }
        }
#endif
    }

    internal static class MotionCodec
    {
        private const uint Magic = 0x504C434D; // "MCLP"
        private const byte FlagPbgra32 = 1;
        private const byte FlagTemporal = 2;
        private const byte FlagSubGreen = 4;
        private const byte FlagChunked = 8;

        private static byte Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = p >= a ? p - a : a - p;
            int pb = p >= b ? p - b : b - p;
            int pc = p >= c ? p - c : c - p;
            if (pa <= pb && pa <= pc) return (byte)a;
            return pb <= pc ? (byte)b : (byte)c;
        }

#if BAKE
        public static void AlignCropGrid(Rect bounds, int w, int h, ref int minX, ref int minY, ref int maxX, ref int maxY)
        {
            const int d = MotionFrames.IdleDensity;
            if (Math.Abs(bounds.Width * d - w) < 1e-6 && Math.Abs(bounds.Height * d - h) < 1e-6)
            {
                minX -= minX % d;
                minY -= minY % d;
                int rx = w % d;
                int curW = maxX - minX + 1;
                int remW = (curW - rx) % d;
                if (remW < 0) remW += d;
                if (remW != 0) curW += d - remW;
                maxX = Math.Min(w - 1, minX + curW - 1);
                int ry = h % d;
                int curH = maxY - minY + 1;
                int remH = (curH - ry) % d;
                if (remH < 0) remH += d;
                if (remH != 0) curH += d - remH;
                maxY = Math.Min(h - 1, minY + curH - 1);
            }
        }

        public static Rect SubRect(Rect bounds, int fullW, int fullH, int minX, int minY, int cw, int ch)
        {
            double cx = bounds.X + (minX * bounds.Width) / fullW;
            double cy = bounds.Y + (minY * bounds.Height) / fullH;
            double cbw = (cw * bounds.Width) / fullW;
            double cbh = (ch * bounds.Height) / fullH;
            if (Math.Abs(bounds.Width * MotionFrames.IdleDensity - fullW) < 1e-6 &&
                Math.Abs(bounds.Height * MotionFrames.IdleDensity - fullH) < 1e-6)
            {
                double rx = Math.Round(bounds.X * MotionFrames.IdleDensity);
                if (Math.Abs(rx - bounds.X * MotionFrames.IdleDensity) < 1e-6) cx = (rx + minX) / MotionFrames.IdleDensity;
                double ry = Math.Round(bounds.Y * MotionFrames.IdleDensity);
                if (Math.Abs(ry - bounds.Y * MotionFrames.IdleDensity) < 1e-6) cy = (ry + minY) / MotionFrames.IdleDensity;
                cbw = cw / (double)MotionFrames.IdleDensity;
                cbh = ch / (double)MotionFrames.IdleDensity;
            }
            return new Rect(cx, cy, cbw, cbh);
        }

        public static byte[] EncodeBitmaps(BitmapSource[] images, Rect[] bounds, bool tightCrop, bool allowTemporal, int keyInterval = 16)
        {
            int n = images.Length;
            var rawPx = new byte[n][];
            var fullW = new int[n];
            var fullH = new int[n];
            var cropX = new int[n];
            var cropY = new int[n];
            var cropW = new int[n];
            var cropH = new int[n];
            var tightFrames = new MotionClipFrame[n];
            double dpiX = images[0].DpiX, dpiY = images[0].DpiY;
            bool allSameFull = true;

            for (int i = 0; i < n; i++)
            {
                var src = images[i].Format == PixelFormats.Bgra32
                    ? images[i]
                    : new FormatConvertedBitmap(images[i], PixelFormats.Bgra32, null, 0);
                int w = src.PixelWidth, h = src.PixelHeight;
                fullW[i] = w; fullH[i] = h;
                if (i > 0 && (w != fullW[0] || h != fullH[0] || bounds[i] != bounds[0])) allSameFull = false;
                var px = new byte[w * h * 4];
                src.CopyPixels(px, w * 4, 0);
                int minX = w, minY = h, maxX = -1, maxY = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * w * 4;
                    for (int x = 0; x < w; x++)
                    {
                        int o = row + (x << 2);
                        if (px[o + 3] == 0)
                        {
                            px[o] = px[o + 1] = px[o + 2] = 0;
                            continue;
                        }
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
                }
                rawPx[i] = px;
                bool overflow = bounds[i].X < 0 || bounds[i].Y < 0 ||
                    bounds[i].Right > MotionFrames.Width || bounds[i].Bottom > MotionFrames.Height;
                if (!tightCrop || overflow)
                {
                    cropX[i] = 0; cropY[i] = 0; cropW[i] = w; cropH[i] = h;
                    tightFrames[i] = new MotionClipFrame(px, w, h, bounds[i]);
                }
                else
                {
                    if (maxX < minX) { minX = minY = maxX = maxY = 0; }
                    else
                    {
                        minX = Math.Max(0, minX - 2);
                        minY = Math.Max(0, minY - 2);
                        maxX = Math.Min(w - 1, maxX + 2);
                        maxY = Math.Min(h - 1, maxY + 2);
                        AlignCropGrid(bounds[i], w, h, ref minX, ref minY, ref maxX, ref maxY);
                    }
                    int cw = maxX - minX + 1, ch = maxY - minY + 1;
                    cropX[i] = minX; cropY[i] = minY; cropW[i] = cw; cropH[i] = ch;
                    var cropped = new byte[cw * ch * 4];
                    for (int y = 0; y < ch; y++)
                        Buffer.BlockCopy(px, ((minY + y) * w + minX) * 4, cropped, y * cw * 4, cw * 4);
                    tightFrames[i] = new MotionClipFrame(cropped, cw, ch, SubRect(bounds[i], w, h, minX, minY, cw, ch));
                }
            }

            MotionClipFrame[] unionFrames = null;
            if (allowTemporal && n > 1 && allSameFull)
            {
                int uMinX = fullW[0], uMinY = fullH[0], uMaxX = -1, uMaxY = -1;
                for (int i = 0; i < n; i++)
                {
                    if (cropX[i] < uMinX) uMinX = cropX[i];
                    if (cropY[i] < uMinY) uMinY = cropY[i];
                    if (cropX[i] + cropW[i] - 1 > uMaxX) uMaxX = cropX[i] + cropW[i] - 1;
                    if (cropY[i] + cropH[i] - 1 > uMaxY) uMaxY = cropY[i] + cropH[i] - 1;
                }
                if (tightCrop && !(bounds[0].X < 0 || bounds[0].Y < 0 || bounds[0].Right > MotionFrames.Width || bounds[0].Bottom > MotionFrames.Height))
                    AlignCropGrid(bounds[0], fullW[0], fullH[0], ref uMinX, ref uMinY, ref uMaxX, ref uMaxY);
                int uw = uMaxX - uMinX + 1, uh = uMaxY - uMinY + 1;
                Rect uRect = tightCrop && !(bounds[0].X < 0 || bounds[0].Y < 0 || bounds[0].Right > MotionFrames.Width || bounds[0].Bottom > MotionFrames.Height)
                    ? SubRect(bounds[0], fullW[0], fullH[0], uMinX, uMinY, uw, uh)
                    : bounds[0];
                unionFrames = new MotionClipFrame[n];
                for (int i = 0; i < n; i++)
                {
                    byte[] buf;
                    if (uw == fullW[0] && uh == fullH[0] && uMinX == 0 && uMinY == 0)
                        buf = rawPx[i];
                    else
                    {
                        buf = new byte[uw * uh * 4];
                        for (int y = 0; y < uh; y++)
                            Buffer.BlockCopy(rawPx[i], ((uMinY + y) * fullW[0] + uMinX) * 4, buf, y * uw * 4, uw * 4);
                    }
                    unionFrames[i] = new MotionClipFrame(buf, uw, uh, uRect);
                }
            }

            return EncodeBest(tightFrames, unionFrames, false, dpiX, dpiY, keyInterval);
        }

        public static byte[] EncodeBest(MotionClipFrame[] spatialFrames, MotionClipFrame[] temporalFrames,
            bool isPbgra32, double dpiX, double dpiY, int keyInterval = 16)
        {
            byte[] spatial = EncodeSpatial(spatialFrames, isPbgra32, dpiX, dpiY, keyInterval);
            byte[] best = spatial;
            MotionClipFrame[] expected = spatialFrames;

            if (temporalFrames != null && temporalFrames.Length > 1)
            {
                byte[] temporal = EncodeTemporal(temporalFrames, isPbgra32, dpiX, dpiY, keyInterval);
                if (temporal.Length < best.Length)
                {
                    best = temporal;
                    expected = temporalFrames;
                }
            }

            // Build-time bit-exact verification: round-trip decode and assert 0 byte diff!
            int count;
            var check = DecodeAllRaw(best, out count);
            if (count != expected.Length) throw new InvalidDataException("Codec frame count mismatch");
            for (int i = 0; i < count; i++)
            {
                byte[] a = expected[i].Pixels, b = check[i].Pixels;
                if (a.Length != b.Length || expected[i].Width != check[i].Width || expected[i].Height != check[i].Height)
                    throw new InvalidDataException("Codec dimension mismatch at frame " + i);
                for (int k = 0; k < a.Length; k++)
                    if (a[k] != b[k]) throw new InvalidDataException("Codec byte mismatch at frame " + i + " offset " + k);
            }
            return best;
        }

        private static byte[] EncodeSpatial(MotionClipFrame[] frames, bool isPbgra32, double dpiX, double dpiY, int keyInterval)
        {
            int n = frames.Length;
            bool chunked = n > 1 && keyInterval > 0 && keyInterval < n;
            byte flags = (byte)((isPbgra32 ? FlagPbgra32 : 0) | FlagSubGreen | (chunked ? FlagChunked : 0));
            using (var outMs = new MemoryStream())
            using (var bw = new BinaryWriter(outMs))
            {
                bw.Write(Magic);
                bw.Write((byte)1);
                bw.Write(flags);
                bw.Write((ushort)n);
                bw.Write((ushort)(chunked ? keyInterval : 0));
                bw.Write((ushort)0);
                bw.Write((ushort)0);
                bw.Write((float)dpiX);
                bw.Write((float)dpiY);
                for (int i = 0; i < n; i++)
                {
                    var f = frames[i];
                    bw.Write(f.Bounds.X);
                    bw.Write(f.Bounds.Y);
                    bw.Write(f.Bounds.Width);
                    bw.Write(f.Bounds.Height);
                    bw.Write((ushort)f.Width);
                    bw.Write((ushort)f.Height);
                }
                if (!chunked)
                {
                    bw.Flush();
                    using (var ds = new DeflateStream(outMs, CompressionLevel.Optimal, true))
                    {
                        for (int i = 0; i < n; i++)
                            WriteSpatialFrame(ds, frames[i].Pixels, frames[i].Width, frames[i].Height);
                    }
                }
                else
                {
                    int chunkCount = (n + keyInterval - 1) / keyInterval;
                    var chunks = new byte[chunkCount][];
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int start = ci * keyInterval, end = Math.Min(n, start + keyInterval);
                        using (var cms = new MemoryStream())
                        {
                            using (var ds = new DeflateStream(cms, CompressionLevel.Optimal, true))
                                for (int fi = start; fi < end; fi++)
                                    WriteSpatialFrame(ds, frames[fi].Pixels, frames[fi].Width, frames[fi].Height);
                            chunks[ci] = cms.ToArray();
                        }
                    }
                    bw.Write((ushort)chunkCount);
                    for (int ci = 0; ci < chunkCount; ci++) bw.Write(chunks[ci].Length);
                    for (int ci = 0; ci < chunkCount; ci++) bw.Write(chunks[ci]);
                }
                return outMs.ToArray();
            }
        }

        private static byte[] EncodeTemporal(MotionClipFrame[] frames, bool isPbgra32, double dpiX, double dpiY, int keyInterval)
        {
            int n = frames.Length;
            int w = frames[0].Width, h = frames[0].Height;
            if (keyInterval <= 0 || keyInterval > n) keyInterval = n;
            int chunkCount = (n + keyInterval - 1) / keyInterval;
            var chunks = new byte[chunkCount][];
            int pxCount = w * h;
            var cur = new byte[pxCount * 4];
            var prev = new byte[pxCount * 4];
            var plane = new byte[pxCount];

            for (int ci = 0; ci < chunkCount; ci++)
            {
                int start = ci * keyInterval;
                int end = Math.Min(n, start + keyInterval);
                using (var cms = new MemoryStream())
                {
                    using (var ds = new DeflateStream(cms, CompressionLevel.Optimal, true))
                    {
                        for (int fi = start; fi < end; fi++)
                        {
                            ToSubGreenPlanar(frames[fi].Pixels, cur, pxCount);
                            if (fi == start)
                                WritePlanarPaeth(ds, cur, w, h, plane);
                            else
                            {
                                for (int ch = 0; ch < 4; ch++)
                                {
                                    int chBase = ch * pxCount;
                                    for (int p = 0; p < pxCount; p++)
                                        plane[p] = (byte)(cur[chBase + p] - prev[chBase + p]);
                                    ds.Write(plane, 0, pxCount);
                                }
                            }
                            Buffer.BlockCopy(cur, 0, prev, 0, cur.Length);
                        }
                    }
                    chunks[ci] = cms.ToArray();
                }
            }

            byte flags = (byte)((isPbgra32 ? FlagPbgra32 : 0) | FlagTemporal | FlagSubGreen);
            using (var outMs = new MemoryStream())
            using (var bw = new BinaryWriter(outMs))
            {
                bw.Write(Magic);
                bw.Write((byte)1);
                bw.Write(flags);
                bw.Write((ushort)n);
                bw.Write((ushort)keyInterval);
                bw.Write((ushort)w);
                bw.Write((ushort)h);
                bw.Write((float)dpiX);
                bw.Write((float)dpiY);
                for (int i = 0; i < n; i++)
                {
                    var f = frames[i];
                    bw.Write(f.Bounds.X);
                    bw.Write(f.Bounds.Y);
                    bw.Write(f.Bounds.Width);
                    bw.Write(f.Bounds.Height);
                    bw.Write((ushort)f.Width);
                    bw.Write((ushort)f.Height);
                }
                bw.Write((ushort)chunkCount);
                for (int ci = 0; ci < chunkCount; ci++) bw.Write(chunks[ci].Length);
                for (int ci = 0; ci < chunkCount; ci++) bw.Write(chunks[ci]);
                return outMs.ToArray();
            }
        }

        private static void ToSubGreenPlanar(byte[] src, byte[] planar, int pxCount)
        {
            int p1 = pxCount, p2 = pxCount * 2, p3 = pxCount * 3;
            for (int p = 0; p < pxCount; p++)
            {
                int o = p << 2;
                byte b = src[o], g = src[o + 1], r = src[o + 2], a = src[o + 3];
                planar[p] = (byte)(b - g);
                planar[p1 + p] = g;
                planar[p2 + p] = (byte)(r - g);
                planar[p3 + p] = a;
            }
        }

        private static void WriteSpatialFrame(Stream ds, byte[] pixels, int w, int h)
        {
            int pxCount = w * h;
            var planar = new byte[pxCount * 4];
            var plane = new byte[pxCount];
            ToSubGreenPlanar(pixels, planar, pxCount);
            WritePlanarPaeth(ds, planar, w, h, plane);
        }

        private static void WritePlanarPaeth(Stream ds, byte[] planar, int w, int h, byte[] plane)
        {
            int pxCount = w * h;
            for (int ch = 0; ch < 4; ch++)
            {
                int chBase = ch * pxCount;
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    int pRow = chBase + row;
                    int upRow = pRow - w;
                    for (int x = 0; x < w; x++)
                    {
                        int a = x > 0 ? planar[pRow + x - 1] : 0;
                        int b = y > 0 ? planar[upRow + x] : 0;
                        int c = (x > 0 && y > 0) ? planar[upRow + x - 1] : 0;
                        plane[row + x] = (byte)(planar[pRow + x] - Paeth(a, b, c));
                    }
                }
                ds.Write(plane, 0, pxCount);
            }
        }

        public static Rect[] ReadHeaderBounds(byte[] blob)
        {
            using (var ms = new MemoryStream(blob, false))
            using (var br = new BinaryReader(ms))
            {
                if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                br.ReadByte(); br.ReadByte();
                int count = br.ReadUInt16();
                br.ReadUInt16(); br.ReadUInt16(); br.ReadUInt16();
                br.ReadSingle(); br.ReadSingle();
                var rects = new Rect[count];
                for (int i = 0; i < count; i++)
                {
                    rects[i] = new Rect(br.ReadDouble(), br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
                    br.ReadUInt16(); br.ReadUInt16();
                }
                return rects;
            }
        }
#endif

        private static void FromSubGreenPlanar(byte[] planar, byte[] dst, int pxCount)
        {
            int p1 = pxCount, p2 = pxCount * 2, p3 = pxCount * 3;
            for (int p = 0; p < pxCount; p++)
            {
                int o = p << 2;
                byte g = planar[p1 + p];
                dst[o] = (byte)(planar[p] + g);
                dst[o + 1] = g;
                dst[o + 2] = (byte)(planar[p2 + p] + g);
                dst[o + 3] = planar[p3 + p];
            }
        }

        private static void ReadPlanarPaeth(Stream ds, byte[] planar, int w, int h, byte[] plane)
        {
            int pxCount = w * h;
            for (int ch = 0; ch < 4; ch++)
            {
                ReadFull(ds, plane, pxCount);
                int chBase = ch * pxCount;
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    int pRow = chBase + row;
                    int upRow = pRow - w;
                    for (int x = 0; x < w; x++)
                    {
                        int a = x > 0 ? planar[pRow + x - 1] : 0;
                        int b = y > 0 ? planar[upRow + x] : 0;
                        int c = (x > 0 && y > 0) ? planar[upRow + x - 1] : 0;
                        planar[pRow + x] = (byte)(plane[row + x] + Paeth(a, b, c));
                    }
                }
            }
        }

        private static void ReadPlanarTemporalDelta(Stream ds, byte[] planar, int pxCount, byte[] plane)
        {
            for (int ch = 0; ch < 4; ch++)
            {
                ReadFull(ds, plane, pxCount);
                int chBase = ch * pxCount;
                for (int p = 0; p < pxCount; p++)
                    planar[chBase + p] = (byte)(planar[chBase + p] + plane[p]);
            }
        }

        private static void ReadFull(Stream s, byte[] buf, int count)
        {
            int r = 0;
            while (r < count)
            {
                int n = s.Read(buf, r, count - r);
                if (n <= 0) throw new EndOfStreamException();
                r += n;
            }
        }

        public static MotionClipFrame[] DecodeAllRaw(byte[] blob, out int count)
        {
            using (var ms = new MemoryStream(blob, false))
            using (var br = new BinaryReader(ms))
            {
                if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                byte ver = br.ReadByte();
                if (ver != 1) throw new InvalidDataException("Unsupported clip version " + ver);
                byte flags = br.ReadByte();
                bool temporal = (flags & FlagTemporal) != 0;
                bool chunked = (flags & FlagChunked) != 0;
                count = br.ReadUInt16();
                int keyInterval = br.ReadUInt16();
                int uw = br.ReadUInt16(), uh = br.ReadUInt16();
                br.ReadSingle(); br.ReadSingle();

                var bounds = new Rect[count];
                var widths = new int[count];
                var heights = new int[count];
                for (int i = 0; i < count; i++)
                {
                    bounds[i] = new Rect(br.ReadDouble(), br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
                    widths[i] = br.ReadUInt16();
                    heights[i] = br.ReadUInt16();
                }

                var result = new MotionClipFrame[count];
                if (!temporal && !chunked)
                {
                    using (var ds = new DeflateStream(ms, CompressionMode.Decompress, true))
                    {
                        byte[] planar = null, plane = null;
                        for (int i = 0; i < count; i++)
                        {
                            int w = widths[i], h = heights[i], pxCount = w * h;
                            if (planar == null || planar.Length < pxCount * 4) planar = new byte[pxCount * 4];
                            if (plane == null || plane.Length < pxCount) plane = new byte[pxCount];
                            ReadPlanarPaeth(ds, planar, w, h, plane);
                            var px = new byte[pxCount * 4];
                            FromSubGreenPlanar(planar, px, pxCount);
                            result[i] = new MotionClipFrame(px, w, h, bounds[i]);
                        }
                    }
                }
                else if (!temporal)
                {
                    int chunkCount = br.ReadUInt16();
                    var chunkLens = new int[chunkCount];
                    for (int ci = 0; ci < chunkCount; ci++) chunkLens[ci] = br.ReadInt32();
                    byte[] planar = null, plane = null;
                    int fi = 0;
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int end = Math.Min(count, fi + keyInterval);
                        using (var cms = new BoundedStream(ms, chunkLens[ci], true))
                        using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        {
                            for (int f = fi; f < end; f++)
                            {
                                int w = widths[f], h = heights[f], pxCount = w * h;
                                if (planar == null || planar.Length < pxCount * 4) planar = new byte[pxCount * 4];
                                if (plane == null || plane.Length < pxCount) plane = new byte[pxCount];
                                ReadPlanarPaeth(ds, planar, w, h, plane);
                                var px = new byte[pxCount * 4];
                                FromSubGreenPlanar(planar, px, pxCount);
                                result[f] = new MotionClipFrame(px, w, h, bounds[f]);
                            }
                        }
                        fi = end;
                    }
                }
                else
                {
                    int chunkCount = br.ReadUInt16();
                    var chunkLens = new int[chunkCount];
                    for (int ci = 0; ci < chunkCount; ci++) chunkLens[ci] = br.ReadInt32();
                    int pxCount = uw * uh;
                    var planar = new byte[pxCount * 4];
                    var plane = new byte[pxCount];
                    int fi = 0;
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int chunkStart = (int)ms.Position;
                        int chunkLen = chunkLens[ci];
                        int end = Math.Min(count, fi + keyInterval);
                        using (var cms = new MemoryStream(blob, chunkStart, chunkLen, false))
                        using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        {
                            for (int f = fi; f < end; f++)
                            {
                                if (f == fi) ReadPlanarPaeth(ds, planar, uw, uh, plane);
                                else ReadPlanarTemporalDelta(ds, planar, pxCount, plane);
                                var px = new byte[pxCount * 4];
                                FromSubGreenPlanar(planar, px, pxCount);
                                result[f] = new MotionClipFrame(px, uw, uh, bounds[f]);
                            }
                        }
                        ms.Position = chunkStart + chunkLen;
                        fi = end;
                    }
                }
                return result;
            }
        }

        public static DrawingImage[] DecodeAllDrawings(MotionPack pack, string entryName)
        {
            int entryLen;
            using (var s = pack.OpenEntryStream(entryName, out entryLen))
            using (var br = new BinaryReader(s))
            {
                if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                byte ver = br.ReadByte();
                if (ver != 1) throw new InvalidDataException("Unsupported clip version " + ver);
                byte flags = br.ReadByte();
                PixelFormat fmt = (flags & FlagPbgra32) != 0 ? PixelFormats.Pbgra32 : PixelFormats.Bgra32;
                bool temporal = (flags & FlagTemporal) != 0;
                bool chunked = (flags & FlagChunked) != 0;
                int count = br.ReadUInt16();
                int keyInterval = br.ReadUInt16();
                int uw = br.ReadUInt16(), uh = br.ReadUInt16();
                double dpiX = br.ReadSingle(), dpiY = br.ReadSingle();

                var bounds = new Rect[count];
                var widths = new int[count];
                var heights = new int[count];
                for (int i = 0; i < count; i++)
                {
                    bounds[i] = new Rect(br.ReadDouble(), br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
                    widths[i] = br.ReadUInt16();
                    heights[i] = br.ReadUInt16();
                }

                var drawings = new DrawingImage[count];
                if (!temporal && !chunked)
                {
                    using (var ds = new DeflateStream(s, CompressionMode.Decompress, true))
                    {
                        byte[] planar = null, plane = null, px = null;
                        for (int i = 0; i < count; i++)
                        {
                            int w = widths[i], h = heights[i], pxCount = w * h;
                            if (planar == null || planar.Length < pxCount * 4) planar = new byte[pxCount * 4];
                            if (plane == null || plane.Length < pxCount) plane = new byte[pxCount];
                            if (px == null || px.Length < pxCount * 4) px = new byte[pxCount * 4];
                            ReadPlanarPaeth(ds, planar, w, h, plane);
                            FromSubGreenPlanar(planar, px, pxCount);
                            var bmp = BitmapSource.Create(w, h, dpiX, dpiY, fmt, null, px, w * 4);
                            bmp.Freeze();
                            drawings[i] = MotionFrames.Drawing(bmp, bounds[i]);
                        }
                    }
                }
                else if (!temporal)
                {
                    int chunkCount = br.ReadUInt16();
                    var chunkLens = new int[chunkCount];
                    for (int ci = 0; ci < chunkCount; ci++) chunkLens[ci] = br.ReadInt32();
                    byte[] planar = null, plane = null, px = null;
                    int fi = 0;
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int end = Math.Min(count, fi + keyInterval);
                        using (var cms = new BoundedStream(s, chunkLens[ci], true))
                        using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        {
                            for (int f = fi; f < end; f++)
                            {
                                int w = widths[f], h = heights[f], pxCount = w * h;
                                if (planar == null || planar.Length < pxCount * 4) planar = new byte[pxCount * 4];
                                if (plane == null || plane.Length < pxCount) plane = new byte[pxCount];
                                if (px == null || px.Length < pxCount * 4) px = new byte[pxCount * 4];
                                ReadPlanarPaeth(ds, planar, w, h, plane);
                                FromSubGreenPlanar(planar, px, pxCount);
                                var bmp = BitmapSource.Create(w, h, dpiX, dpiY, fmt, null, px, w * 4);
                                bmp.Freeze();
                                drawings[f] = MotionFrames.Drawing(bmp, bounds[f]);
                            }
                        }
                        fi = end;
                    }
                }
                else
                {
                    int chunkCount = br.ReadUInt16();
                    var chunkLens = new int[chunkCount];
                    for (int ci = 0; ci < chunkCount; ci++) chunkLens[ci] = br.ReadInt32();
                    int pxCount = uw * uh;
                    var planar = new byte[pxCount * 4];
                    var plane = new byte[pxCount];
                    var px = new byte[pxCount * 4];
                    int fi = 0;
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int end = Math.Min(count, fi + keyInterval);
                        using (var cms = new BoundedStream(s, chunkLens[ci], true))
                        using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        {
                            for (int f = fi; f < end; f++)
                            {
                                if (f == fi) ReadPlanarPaeth(ds, planar, uw, uh, plane);
                                else ReadPlanarTemporalDelta(ds, planar, pxCount, plane);
                                FromSubGreenPlanar(planar, px, pxCount);
                                var bmp = BitmapSource.Create(uw, uh, dpiX, dpiY, fmt, null, px, uw * 4);
                                bmp.Freeze();
                                drawings[f] = MotionFrames.Drawing(bmp, bounds[f]);
                            }
                        }
                        fi = end;
                    }
                }
                return drawings;
            }
        }

        public static void StreamRawFrames(MotionPack pack, string entryName, Action<int, int, int, byte[]> onFrame)
        {
            int entryLen;
            using (var s = pack.OpenEntryStream(entryName, out entryLen))
            using (var br = new BinaryReader(s))
            {
                if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                byte ver = br.ReadByte();
                if (ver != 1) throw new InvalidDataException("Unsupported clip version " + ver);
                byte flags = br.ReadByte();
                bool temporal = (flags & FlagTemporal) != 0;
                bool chunked = (flags & FlagChunked) != 0;
                int count = br.ReadUInt16();
                int keyInterval = br.ReadUInt16();
                int uw = br.ReadUInt16(), uh = br.ReadUInt16();
                br.ReadSingle(); br.ReadSingle();

                var widths = new int[count];
                var heights = new int[count];
                for (int i = 0; i < count; i++)
                {
                    br.ReadDouble(); br.ReadDouble(); br.ReadDouble(); br.ReadDouble();
                    widths[i] = br.ReadUInt16();
                    heights[i] = br.ReadUInt16();
                }

                if (!temporal && !chunked)
                {
                    using (var ds = new DeflateStream(s, CompressionMode.Decompress, true))
                    {
                        byte[] planar = null, plane = null, px = null;
                        for (int i = 0; i < count; i++)
                        {
                            int w = widths[i], h = heights[i], pxCount = w * h;
                            if (planar == null || planar.Length < pxCount * 4) planar = new byte[pxCount * 4];
                            if (plane == null || plane.Length < pxCount) plane = new byte[pxCount];
                            if (px == null || px.Length < pxCount * 4) px = new byte[pxCount * 4];
                            ReadPlanarPaeth(ds, planar, w, h, plane);
                            FromSubGreenPlanar(planar, px, pxCount);
                            onFrame(i, w, h, px);
                        }
                    }
                }
                else if (!temporal)
                {
                    int chunkCount = br.ReadUInt16();
                    var chunkLens = new int[chunkCount];
                    for (int ci = 0; ci < chunkCount; ci++) chunkLens[ci] = br.ReadInt32();
                    byte[] planar = null, plane = null, px = null;
                    int fi = 0;
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int end = Math.Min(count, fi + keyInterval);
                        using (var cms = new BoundedStream(s, chunkLens[ci], true))
                        using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        {
                            for (int f = fi; f < end; f++)
                            {
                                int w = widths[f], h = heights[f], pxCount = w * h;
                                if (planar == null || planar.Length < pxCount * 4) planar = new byte[pxCount * 4];
                                if (plane == null || plane.Length < pxCount) plane = new byte[pxCount];
                                if (px == null || px.Length < pxCount * 4) px = new byte[pxCount * 4];
                                ReadPlanarPaeth(ds, planar, w, h, plane);
                                FromSubGreenPlanar(planar, px, pxCount);
                                onFrame(f, w, h, px);
                            }
                        }
                        fi = end;
                    }
                }
                else
                {
                    int chunkCount = br.ReadUInt16();
                    var chunkLens = new int[chunkCount];
                    for (int ci = 0; ci < chunkCount; ci++) chunkLens[ci] = br.ReadInt32();
                    int pxCount = uw * uh;
                    var planar = new byte[pxCount * 4];
                    var plane = new byte[pxCount];
                    var px = new byte[pxCount * 4];
                    int fi = 0;
                    for (int ci = 0; ci < chunkCount; ci++)
                    {
                        int end = Math.Min(count, fi + keyInterval);
                        using (var cms = new BoundedStream(s, chunkLens[ci], true))
                        using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        {
                            for (int f = fi; f < end; f++)
                            {
                                if (f == fi) ReadPlanarPaeth(ds, planar, uw, uh, plane);
                                else ReadPlanarTemporalDelta(ds, planar, pxCount, plane);
                                FromSubGreenPlanar(planar, px, pxCount);
                                onFrame(f, uw, uh, px);
                            }
                        }
                        fi = end;
                    }
                }
            }
        }

        public static DrawingImage[] DecodeAllDrawings(byte[] blob)
        {
            PixelFormat fmt;
            double dpiX, dpiY;
            using (var ms = new MemoryStream(blob, false))
            using (var br = new BinaryReader(ms))
            {
                if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                br.ReadByte();
                byte flags = br.ReadByte();
                fmt = (flags & FlagPbgra32) != 0 ? PixelFormats.Pbgra32 : PixelFormats.Bgra32;
                br.ReadUInt16(); br.ReadUInt16(); br.ReadUInt16(); br.ReadUInt16();
                dpiX = br.ReadSingle(); dpiY = br.ReadSingle();
            }
            int count;
            var raw = DecodeAllRaw(blob, out count);
            var drawings = new DrawingImage[count];
            for (int i = 0; i < count; i++)
            {
                var f = raw[i];
                var bmp = BitmapSource.Create(f.Width, f.Height, dpiX, dpiY, fmt, null, f.Pixels, f.Width * 4);
                bmp.Freeze();
                drawings[i] = MotionFrames.Drawing(bmp, f.Bounds);
            }
            return drawings;
        }

        public static MotionClipFrame DecodeFirstFrameRaw(MotionPack pack, string entryName)
        {
            int entryLen;
            using (var s = pack.OpenEntryStream(entryName, out entryLen))
            using (var br = new BinaryReader(s))
            {
                if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                byte ver = br.ReadByte();
                if (ver != 1) throw new InvalidDataException("Unsupported clip version " + ver);
                byte flags = br.ReadByte();
                bool temporal = (flags & FlagTemporal) != 0;
                bool chunked = (flags & FlagChunked) != 0;
                int count = br.ReadUInt16();
                if (count < 1) throw new InvalidDataException("Empty clip " + entryName);
                br.ReadUInt16(); // keyInterval
                int uw = br.ReadUInt16(), uh = br.ReadUInt16();
                br.ReadSingle(); br.ReadSingle();
                var b0 = new Rect(br.ReadDouble(), br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
                int w0 = br.ReadUInt16(), h0 = br.ReadUInt16();
                for (int i = 1; i < count; i++) { br.ReadDouble(); br.ReadDouble(); br.ReadDouble(); br.ReadDouble(); br.ReadUInt16(); br.ReadUInt16(); }
                if (temporal || chunked)
                {
                    int fw = temporal ? uw : w0, fh = temporal ? uh : h0;
                    int chunks = br.ReadUInt16();
                    int len0 = br.ReadInt32();
                    for (int ci = 1; ci < chunks; ci++) br.ReadInt32();
                    int pxCount = fw * fh;
                    var planar = new byte[pxCount * 4];
                    var plane = new byte[pxCount];
                    using (var cms = new BoundedStream(s, len0, true))
                    using (var ds = new DeflateStream(cms, CompressionMode.Decompress))
                        ReadPlanarPaeth(ds, planar, fw, fh, plane);
                    var px = new byte[pxCount * 4];
                    FromSubGreenPlanar(planar, px, pxCount);
                    return new MotionClipFrame(px, fw, fh, b0);
                }
                else
                {
                    int pxCount = w0 * h0;
                    var planar = new byte[pxCount * 4];
                    var plane = new byte[pxCount];
                    using (var ds = new DeflateStream(s, CompressionMode.Decompress, true))
                        ReadPlanarPaeth(ds, planar, w0, h0, plane);
                    var px = new byte[pxCount * 4];
                    FromSubGreenPlanar(planar, px, pxCount);
                    return new MotionClipFrame(px, w0, h0, b0);
                }
            }
        }

        internal sealed class StreamingClip : IDisposable
        {
            private readonly MotionPack pack;
            private readonly string entryName;
            private PixelFormat fmt;
            private bool temporal, chunked;
            private int count, keyInterval, uw, uh, maxPxCount;
            private double dpiX, dpiY;
            private Rect[] bounds;
            private int[] widths, heights;
            private int[] chunkOffsets, chunkLengths;

            private int activeChunk = -1;
            private int currentIndex = -1;
            private Stream chunkStream;
            private DeflateStream chunkDs;
            private byte[] planar, plane, pixelScratch;
            private DrawingImage currentImage;
            private WriteableBitmap liveWb;
            private ImageDrawing liveImgDrawing;
            private DrawingImage liveImage;
            private int liveIndex = -1;
            private DrawingImage[] fallbackAll;

            public int FrameCount { get { EnsureHeader(); return count; } }
            public bool IsLoaded { get { return activeChunk >= 0 || planar != null || fallbackAll != null || currentImage != null || liveWb != null; } }

            public StreamingClip(MotionPack pack, string entryName)
            {
                this.pack = pack;
                this.entryName = entryName;
            }

            private void EnsureHeader()
            {
                if (bounds != null) return;
                int entryLen;
                using (var s = pack.OpenEntryStream(entryName, out entryLen))
                using (var br = new BinaryReader(s))
                {
                    long startPos = s.Position;
                    if (br.ReadUInt32() != Magic) throw new InvalidDataException("Bad clip magic");
                    br.ReadByte();
                    byte flags = br.ReadByte();
                    fmt = (flags & FlagPbgra32) != 0 ? PixelFormats.Pbgra32 : PixelFormats.Bgra32;
                    temporal = (flags & FlagTemporal) != 0;
                    chunked = (flags & FlagChunked) != 0;
                    count = br.ReadUInt16();
                    keyInterval = br.ReadUInt16();
                    uw = br.ReadUInt16();
                    uh = br.ReadUInt16();
                    dpiX = br.ReadSingle();
                    dpiY = br.ReadSingle();
                    bounds = new Rect[count];
                    widths = new int[count];
                    heights = new int[count];
                    maxPxCount = uw * uh;
                    for (int i = 0; i < count; i++)
                    {
                        bounds[i] = new Rect(br.ReadDouble(), br.ReadDouble(), br.ReadDouble(), br.ReadDouble());
                        widths[i] = br.ReadUInt16();
                        heights[i] = br.ReadUInt16();
                        int pc = widths[i] * heights[i];
                        if (pc > maxPxCount) maxPxCount = pc;
                    }
                    if (temporal || chunked)
                    {
                        int chunks = br.ReadUInt16();
                        chunkLengths = new int[chunks];
                        chunkOffsets = new int[chunks];
                        for (int ci = 0; ci < chunks; ci++) chunkLengths[ci] = br.ReadInt32();
                        int off = (int)(s.Position - startPos);
                        for (int ci = 0; ci < chunks; ci++) { chunkOffsets[ci] = off; off += chunkLengths[ci]; }
                    }
                }
            }

            public DrawingImage GetFrame(int index)
            {
                return GetFrame(index, null);
            }

            public byte[] GetPixelsCopy(int index)
            {
                EnsureHeader();
                if (index < 0) index = 0;
                if (index >= count) index = count - 1;
                AdvanceTo(index);
                int w = temporal ? uw : widths[index], h = temporal ? uh : heights[index];
                var copy = new byte[w * h * 4];
                FromSubGreenPlanar(planar, copy, w * h);
                return copy;
            }

            private void AdvanceTo(int index)
            {
                currentImage = null;
                int targetChunk = index / keyInterval;
                if (planar == null)
                {
                    planar = new byte[maxPxCount * 4];
                    plane = new byte[maxPxCount];
                    pixelScratch = new byte[maxPxCount * 4];
                }
                if (targetChunk != activeChunk || index < currentIndex)
                {
                    CloseStream();
                    activeChunk = targetChunk;
                    currentIndex = targetChunk * keyInterval - 1;
                    chunkStream = pack.OpenEntrySubStream(entryName, chunkOffsets[targetChunk], chunkLengths[targetChunk]);
                    chunkDs = new DeflateStream(chunkStream, CompressionMode.Decompress);
                }
                int chunkStart = targetChunk * keyInterval;
                while (currentIndex < index)
                {
                    currentIndex++;
                    if (temporal)
                    {
                        if (currentIndex == chunkStart) ReadPlanarPaeth(chunkDs, planar, uw, uh, plane);
                        else ReadPlanarTemporalDelta(chunkDs, planar, uw * uh, plane);
                    }
                    else
                    {
                        ReadPlanarPaeth(chunkDs, planar, widths[currentIndex], heights[currentIndex], plane);
                    }
                }
            }

            public DrawingImage GetFrame(int index, Func<BitmapSource, DrawingImage> customWrap)
            {
                EnsureHeader();
                if (index < 0) index = 0;
                if (index >= count) index = count - 1;
                if (index == currentIndex && currentImage != null) return currentImage;

                if (!temporal && !chunked)
                {
                    if (fallbackAll == null) fallbackAll = DecodeAllDrawings(pack, entryName);
                    return fallbackAll[index];
                }

                AdvanceTo(index);
                int w = temporal ? uw : widths[index], h = temporal ? uh : heights[index];
                FromSubGreenPlanar(planar, pixelScratch, w * h);
                var bmp = BitmapSource.Create(w, h, dpiX, dpiY, fmt, null, pixelScratch, w * 4);
                bmp.Freeze();
                currentImage = customWrap != null ? customWrap(bmp) : MotionFrames.Drawing(bmp, bounds[index]);
                return currentImage;
            }

            public DrawingImage GetFrameLive(int index)
            {
                EnsureHeader();
                if (!temporal) return GetFrame(index, null);
                if (index < 0) index = 0;
                if (index >= count) index = count - 1;
                if (liveWb == null)
                {
                    liveWb = new WriteableBitmap(uw, uh, dpiX, dpiY, fmt, null);
                    var group = new DrawingGroup();
                    RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.HighQuality);
                    liveImgDrawing = new ImageDrawing(liveWb, bounds[index]);
                    group.Children.Add(new GeometryDrawing(Brushes.Transparent, null,
                        new RectangleGeometry(new Rect(0, 0, MotionFrames.Width, MotionFrames.Height))));
                    group.Children.Add(liveImgDrawing);
                    liveImage = new DrawingImage(group);
                    liveIndex = -1;
                }
                if (index != liveIndex)
                {
                    if (index != currentIndex) AdvanceTo(index);
                    FromSubGreenPlanar(planar, pixelScratch, uw * uh);
                    liveWb.WritePixels(new Int32Rect(0, 0, uw, uh), pixelScratch, uw * 4, 0);
                    if (liveImgDrawing.Rect != bounds[index]) liveImgDrawing.Rect = bounds[index];
                    liveIndex = index;
                }
                return liveImage;
            }

            public void CopyFrameToWriteable(int index, WriteableBitmap wb)
            {
                EnsureHeader();
                if (index < 0) index = 0;
                if (index >= count) index = count - 1;
                if (index != currentIndex || planar == null) AdvanceTo(index);
                FromSubGreenPlanar(planar, pixelScratch, uw * uh);
                wb.WritePixels(new Int32Rect(0, 0, uw, uh), pixelScratch, uw * 4, 0);
            }

            private void CloseStream()
            {
                if (chunkDs != null) { chunkDs.Dispose(); chunkDs = null; }
                if (chunkStream != null) { chunkStream.Dispose(); chunkStream = null; }
                activeChunk = -1;
            }

            public void Release()
            {
                CloseStream();
                planar = null;
                plane = null;
                pixelScratch = null;
                currentImage = null;
                liveWb = null;
                liveImgDrawing = null;
                liveImage = null;
                liveIndex = -1;
                fallbackAll = null;
                currentIndex = -1;
            }

            public void Dispose() { Release(); }
        }
    }
}
