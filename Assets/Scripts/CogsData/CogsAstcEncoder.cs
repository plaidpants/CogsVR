using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CogVR.CogsData
{
    /// <summary>
    /// On-device ASTC texture encoder and binary cache (.cgastc) for Quest (Android ARM64).
    /// Uses ARM's astc-encoder (Apache-2.0) compiled with NEON SIMD as libastcenc_cogvr.so.
    /// Encodes full mipmap chains once at import time so subsequent launches load directly
    /// via Texture2D.LoadRawTextureData with zero PNG decoding or CPU mipmap generation.
    /// </summary>
    public static class CogsAstcEncoder
    {
        private static readonly byte[] Magic = { (byte)'C', (byte)'G', (byte)'A', (byte)'S', (byte)'T', (byte)'C', (byte)'0', (byte)'1' };
        private const int HeaderSize = 24;

        // Medium quality preset (60.0f) gives crisp results on UI/normals/backdrops in ~2-4s total on Quest.
        private const float DefaultQuality = 60.0f;

#if UNITY_ANDROID && !UNITY_EDITOR
        [DllImport("astcenc_cogvr", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr cogvr_astc_create(int blockX, int blockY, int isSrgb, float quality, int threadCount);

        [DllImport("astcenc_cogvr", CallingConvention = CallingConvention.Cdecl)]
        private static extern int cogvr_astc_compress(IntPtr ctx, byte[] rgba, int width, int height, byte[] outBlocks, int outLen);

        [DllImport("astcenc_cogvr", CallingConvention = CallingConvention.Cdecl)]
        private static extern void cogvr_astc_destroy(IntPtr ctx);
#else
        private static IntPtr cogvr_astc_create(int blockX, int blockY, int isSrgb, float quality, int threadCount) => IntPtr.Zero;
        private static int cogvr_astc_compress(IntPtr ctx, byte[] rgba, int width, int height, byte[] outBlocks, int outLen) => -1;
        private static void cogvr_astc_destroy(IntPtr ctx) { }
#endif

        /// <summary>
        /// Must be called on the main thread before starting the background import task.
        /// </summary>
        public static bool IsSupportedOnCurrentDevice()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_4x4) &&
                   SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_6x6);
#else
            return false;
#endif
        }

        public static bool IsNormalMapName(string name)
        {
            return name.IndexOf("-normal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("bump", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Selects ASTC block size and whether a texture should remain uncompressed PNG
        /// (for textures sampled per-pixel on the CPU or composited into procedural textures).
        /// </summary>
        public static void ChooseEncoding(
            string name,
            int width,
            int height,
            out bool isNormal,
            out bool keepUncompressed,
            out int blockX,
            out int blockY)
        {
            isNormal = IsNormalMapName(name);

            // Keep CPU-readback / pixel-composited font & parchment textures uncompressed PNG
            // so the credits scroll and note glyph have exact, artifact-free pixels.
            if (name.IndexOf("font18", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("fontSymbols", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("parchment", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("paper", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                keepUncompressed = true;
                blockX = 0;
                blockY = 0;
                return;
            }

            keepUncompressed = false;

            // Normal maps: 4x4 linear (8 bpp, 4x smaller than RGBA32, preserves fine specular shading).
            if (isNormal)
            {
                blockX = 4;
                blockY = 4;
                return;
            }

            // Fine detail UI plates, text atlases, dials, icons, and small textures (<= 128px): 4x4 sRGB.
            if (width <= 128 || height <= 128 ||
                name.IndexOf("ui", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("plate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("counter", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("award", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("button", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("clock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("dial", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("scroll", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("cursor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("emoji", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("sdf", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("font", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                blockX = 4;
                blockY = 4;
                return;
            }

            // General colour maps & backdrops: 6x6 sRGB (3.56 bpp, ~9x smaller than RGBA32, smooth gradients).
            blockX = 6;
            blockY = 6;
        }

        /// <summary>
        /// Reusable native astcenc context pool for a single import session (thread-safe per sequential import).
        /// If the native library fails to load or throws at any point, ASTC is disabled for the rest of the
        /// session and EncodeAndWriteFile returns false so the caller cleanly falls back to PNG.
        /// </summary>
        public sealed class EncoderSession : IDisposable
        {
            private readonly Dictionary<int, IntPtr> _contexts = new Dictionary<int, IntPtr>();
            private readonly int _threads;
            private bool _disposed;
            private bool _failed;

            public EncoderSession()
            {
                // Leave cores free for VR compositor & head tracking while still encoding fast.
                _threads = Math.Max(2, Math.Min(4, Environment.ProcessorCount - 1));
            }

            private void FailAndDisable(Exception ex)
            {
                if (!_failed)
                {
                    _failed = true;
                    Debug.LogWarning($"[CogVR] ASTC native encoder unavailable ({ex.GetType().Name}: {ex.Message}); falling back to PNG for remaining textures.");
                }
            }

            private IntPtr GetOrCreateContext(int blockX, int blockY, bool isSrgb)
            {
                if (_failed) return IntPtr.Zero;
                int key = (blockX << 8) | (blockY << 1) | (isSrgb ? 1 : 0);
                if (_contexts.TryGetValue(key, out IntPtr existing))
                    return existing;

                try
                {
                    IntPtr ctx = cogvr_astc_create(blockX, blockY, isSrgb ? 1 : 0, DefaultQuality, _threads);
                    if (ctx != IntPtr.Zero)
                        _contexts[key] = ctx;
                    return ctx;
                }
                catch (Exception ex)
                {
                    FailAndDisable(ex);
                    return IntPtr.Zero;
                }
            }

            /// <summary>
            /// Generates the full mipmap chain for an RGBA8 image, encodes every mip to ASTC,
            /// and writes a self-describing .cgastc cache file.
            /// </summary>
            public bool EncodeAndWriteFile(
                byte[] rgbaMip0,
                int width,
                int height,
                int blockX,
                int blockY,
                bool isNormal,
                string outPath,
                out long compressedBytes)
            {
                compressedBytes = 0;
                if (_disposed || _failed || rgbaMip0 == null || width <= 0 || height <= 0)
                    return false;

                bool isSrgb = !isNormal;
                IntPtr ctx = GetOrCreateContext(blockX, blockY, isSrgb);
                if (ctx == IntPtr.Zero)
                    return false;

                int mipCount = ComputeMipCount(width, height);
                var mipBlobs = new List<byte[]>(mipCount);

                // Match the PNG path's orientation: WritePng writes DecodeTextureRaw's bottom-to-top rows
                // as top-to-bottom, and Texture2D.LoadImage flips them back (leaving textures vertically
                // inverted to stand in for Cogs' y = -1 material tiling). LoadRawTextureData does not flip,
                // so flip mip 0 here before generating mipmaps and encoding ASTC blocks.
                byte[] curRgba = FlipRowsVertically(rgbaMip0, width, height);
                int mw = width;
                int mh = height;

                for (int mip = 0; mip < mipCount; mip++)
                {
                    int blocksX = (mw + blockX - 1) / blockX;
                    int blocksY = (mh + blockY - 1) / blockY;
                    int outLen = blocksX * blocksY * 16;
                    var encoded = new byte[outLen];

                    int err;
                    try
                    {
                        err = cogvr_astc_compress(ctx, curRgba, mw, mh, encoded, outLen);
                    }
                    catch (Exception ex)
                    {
                        FailAndDisable(ex);
                        return false;
                    }
                    if (err != 0)
                        return false;

                    mipBlobs.Add(encoded);
                    compressedBytes += outLen;

                    if (mip + 1 < mipCount)
                    {
                        int nw = Math.Max(1, mw >> 1);
                        int nh = Math.Max(1, mh >> 1);
                        curRgba = GenerateNextMip(curRgba, mw, mh, nw, nh, isNormal);
                        mw = nw;
                        mh = nh;
                    }
                }

                using (var fs = File.Open(outPath, FileMode.Create, FileAccess.Write))
                using (var bw = new BinaryWriter(fs))
                {
                    bw.Write(Magic);
                    bw.Write(width);
                    bw.Write(height);
                    bw.Write(mipCount);
                    bw.Write((byte)blockX);
                    bw.Write((byte)blockY);
                    bw.Write((byte)(isNormal ? 1 : 0));
                    bw.Write((byte)0);
                    for (int i = 0; i < mipBlobs.Count; i++)
                        bw.Write(mipBlobs[i]);
                }

                return true;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var kv in _contexts)
                {
                    if (kv.Value != IntPtr.Zero)
                    {
                        try { cogvr_astc_destroy(kv.Value); }
                        catch { }
                    }
                }
                _contexts.Clear();
            }
        }

        /// <summary>
        /// Loads a cached .cgastc file directly into a GPU-compressed Texture2D via LoadRawTextureData,
        /// reading the payload straight into a single buffer with no redundant copy.
        /// </summary>
        public static Texture2D LoadCachedAstcTexture(string path, string name, out long gpuBytes)
        {
            gpuBytes = 0;
            using (var fs = File.OpenRead(path))
            {
                long fileLen = fs.Length;
                if (fileLen <= HeaderSize)
                    return null;

                var header = new byte[HeaderSize];
                if (ReadExact(fs, header, HeaderSize) < HeaderSize)
                    return null;

                for (int i = 0; i < Magic.Length; i++)
                    if (header[i] != Magic[i])
                        return null;

                int width = BitConverter.ToInt32(header, 8);
                int height = BitConverter.ToInt32(header, 12);
                int mipCount = BitConverter.ToInt32(header, 16);
                byte blockX = header[20];
                byte blockY = header[21];
                bool isLinear = header[22] != 0;

                TextureFormat fmt;
                if (blockX == 4 && blockY == 4) fmt = TextureFormat.ASTC_4x4;
                else if (blockX == 5 && blockY == 5) fmt = TextureFormat.ASTC_5x5;
                else if (blockX == 6 && blockY == 6) fmt = TextureFormat.ASTC_6x6;
                else if (blockX == 8 && blockY == 8) fmt = TextureFormat.ASTC_8x8;
                else return null;

                if (!SystemInfo.SupportsTextureFormat(fmt))
                    return null;

                int payloadLen = (int)(fileLen - HeaderSize);
                var payload = new byte[payloadLen];
                if (ReadExact(fs, payload, payloadLen) < payloadLen)
                    return null;

                var tex = new Texture2D(width, height, fmt, mipCount, isLinear);
                tex.name = name;
                tex.LoadRawTextureData(payload);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                gpuBytes = payloadLen;
                return tex;
            }
        }

        private static int ReadExact(Stream s, byte[] buf, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        public static long EstimateUncompressedMipBytes(int width, int height)
        {
            long total = 0;
            int w = width, h = height;
            int mips = ComputeMipCount(width, height);
            for (int i = 0; i < mips; i++)
            {
                total += (long)w * h * 4;
                w = Math.Max(1, w >> 1);
                h = Math.Max(1, h >> 1);
            }
            return total;
        }

        private static int ComputeMipCount(int width, int height)
        {
            int maxDim = Math.Max(width, height);
            int count = 1;
            while (maxDim > 1)
            {
                maxDim >>= 1;
                count++;
            }
            return count;
        }

        private static byte[] FlipRowsVertically(byte[] src, int width, int height)
        {
            int rowBytes = width * 4;
            var dst = new byte[src.Length];
            for (int y = 0; y < height; y++)
            {
                Buffer.BlockCopy(src, (height - 1 - y) * rowBytes, dst, y * rowBytes, rowBytes);
            }
            return dst;
        }

        private static byte[] GenerateNextMip(byte[] src, int sw, int sh, int dw, int dh, bool isNormal)
        {
            var dst = new byte[dw * dh * 4];
            for (int y = 0; y < dh; y++)
            {
                int sy0 = Math.Min(sh - 1, y * 2);
                int sy1 = Math.Min(sh - 1, sy0 + 1);
                for (int x = 0; x < dw; x++)
                {
                    int sx0 = Math.Min(sw - 1, x * 2);
                    int sx1 = Math.Min(sw - 1, sx0 + 1);

                    int i00 = (sy0 * sw + sx0) * 4;
                    int i10 = (sy0 * sw + sx1) * 4;
                    int i01 = (sy1 * sw + sx0) * 4;
                    int i11 = (sy1 * sw + sx1) * 4;
                    int o = (y * dw + x) * 4;

                    if (isNormal)
                    {
                        float nx = (src[i00] + src[i10] + src[i01] + src[i11]) * (0.25f / 127.5f) - 1f;
                        float ny = (src[i00 + 1] + src[i10 + 1] + src[i01 + 1] + src[i11 + 1]) * (0.25f / 127.5f) - 1f;
                        float nz = (src[i00 + 2] + src[i10 + 2] + src[i01 + 2] + src[i11 + 2]) * (0.25f / 127.5f) - 1f;
                        float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (len > 1e-5f) { nx /= len; ny /= len; nz /= len; }
                        else { nx = 0f; ny = 0f; nz = 1f; }
                        dst[o] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((nx * 0.5f + 0.5f) * 255f)));
                        dst[o + 1] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((ny * 0.5f + 0.5f) * 255f)));
                        dst[o + 2] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round((nz * 0.5f + 0.5f) * 255f)));
                        dst[o + 3] = 255;
                    }
                    else
                    {
                        dst[o] = (byte)((src[i00] + src[i10] + src[i01] + src[i11] + 2) >> 2);
                        dst[o + 1] = (byte)((src[i00 + 1] + src[i10 + 1] + src[i01 + 1] + src[i11 + 1] + 2) >> 2);
                        dst[o + 2] = (byte)((src[i00 + 2] + src[i10 + 2] + src[i01 + 2] + src[i11 + 2] + 2) >> 2);
                        dst[o + 3] = (byte)((src[i00 + 3] + src[i10 + 3] + src[i01 + 3] + src[i11 + 3] + 2) >> 2);
                    }
                }
            }
            return dst;
        }
    }
}
