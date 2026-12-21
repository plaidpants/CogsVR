# Building `libastcenc_cogvr.so` (Android `arm64-v8a`)

`Assets/Plugins/Android/libs/arm64-v8a/libastcenc_cogvr.so` is a NEON-accelerated shared library built from
[ARM-software/astc-encoder](https://github.com/ARM-software/astc-encoder) **v5.1.0** (Apache-2.0) plus the
thin C ABI wrapper in [`cogvr_astc_wrapper.cpp`](cogvr_astc_wrapper.cpp).

## Exports

- `cogvr_astc_create(int block_x, int block_y, int is_srgb, float quality, int thread_count)` — allocates an `astcenc_context` for the given block size, color profile (`ASTCENC_PRF_LDR_SRGB` or `ASTCENC_PRF_LDR`), quality preset, and thread count (clamped to `1..8`).
- `cogvr_astc_compress(void* ptr, const uint8_t* rgba, int width, int height, uint8_t* out_blocks, int out_len)` — encodes one 2D RGBA8 mip level into ASTC blocks (dispatching across `thread_count` `std::thread`s when `width * height >= 4096`) and resets the context for reuse.
- `cogvr_astc_destroy(void* ptr)` — frees the context and handle.

## Rebuilding with Unity's Bundled Android NDK (Windows PowerShell)

1. Download and extract ARM `astc-encoder` v5.1.0:
   ```powershell
   curl.exe -fsSL -o astc-encoder-5.1.0.zip https://github.com/ARM-software/astc-encoder/archive/refs/tags/5.1.0.zip
   Expand-Archive -Path astc-encoder-5.1.0.zip -DestinationPath astc-src -Force
   ```

2. Compile and strip with Unity 2022.3 LTS's bundled Android NDK (`arm64-v8a`, API 29, ARM NEON, static `libstdc++` so only `libc.so`, `libdl.so`, and `libm.so` are needed):
   ```powershell
   $ndkBin = "C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\PlaybackEngines\AndroidPlayer\NDK\toolchains\llvm\prebuilt\windows-x86_64\bin"
   $srcDir = ".\astc-src\astc-encoder-5.1.0\Source"
   $outSo  = "Assets\Plugins\Android\libs\arm64-v8a\libastcenc_cogvr.so"

   $cpps = Get-ChildItem "$srcDir\astcenc_*.cpp" |
       Where-Object { $_.Name -ne "astcenc_diagnostic_trace.cpp" } |
       ForEach-Object { $_.FullName }
   $cpps += (Resolve-Path "Native\astcenc\cogvr_astc_wrapper.cpp").Path

   & "$ndkBin\clang++.exe" --target=aarch64-linux-android29 `
       -O3 -std=c++14 -fPIC -shared -fvisibility=hidden -ffp-contract=fast `
       -DASTCENC_NEON=1 -DASTCENC_SSE=0 -DASTCENC_AVX=0 -DASTCENC_POPCNT=0 `
       -DASTCENC_F16C=0 -DASTCENC_SVE=0 -DASTCENC_DECOMPRESS_ONLY=0 `
       -I"$srcDir" -static-libstdc++ -pthread -lm `
       -o "$outSo" @cpps

   & "$ndkBin\llvm-strip.exe" --strip-unneeded "$outSo"
   ```

3. Verify dependencies and exported symbols:
   ```powershell
   & "$ndkBin\llvm-readobj.exe" --needed-libs "$outSo"
   & "$ndkBin\llvm-nm.exe" -D --defined-only "$outSo" | Select-String "cogvr_astc"
   ```
