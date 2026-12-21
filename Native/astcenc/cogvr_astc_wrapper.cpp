#include "astcenc.h"
#include <cstdint>
#include <cstdlib>
#include <thread>
#include <vector>

struct CogvrAstcHandle
{
    astcenc_context* ctx;
    unsigned int thread_count;
};

#define COGVR_EXPORT __attribute__((visibility("default")))

extern "C" {

COGVR_EXPORT void* cogvr_astc_create(int block_x, int block_y, int is_srgb, float quality, int thread_count)
{
    if (block_x < 4 || block_y < 4 || block_x > 12 || block_y > 12)
        return nullptr;
    if (thread_count < 1) thread_count = 1;
    if (thread_count > 8) thread_count = 8;

    astcenc_profile profile = is_srgb ? ASTCENC_PRF_LDR_SRGB : ASTCENC_PRF_LDR;
    astcenc_config cfg{};
    astcenc_error err = astcenc_config_init(profile, (unsigned int)block_x, (unsigned int)block_y, 1, quality, 0, &cfg);
    if (err != ASTCENC_SUCCESS)
        return nullptr;

    astcenc_context* ctx = nullptr;
    err = astcenc_context_alloc(&cfg, (unsigned int)thread_count, &ctx);
    if (err != ASTCENC_SUCCESS || !ctx)
        return nullptr;

    auto* handle = new CogvrAstcHandle();
    handle->ctx = ctx;
    handle->thread_count = (unsigned int)thread_count;
    return handle;
}

COGVR_EXPORT int cogvr_astc_compress(void* ptr, const uint8_t* rgba, int width, int height, uint8_t* out_blocks, int out_len)
{
    if (!ptr || !rgba || !out_blocks || width <= 0 || height <= 0 || out_len <= 0)
        return -1;

    auto* handle = static_cast<CogvrAstcHandle*>(ptr);

    void* slice = const_cast<uint8_t*>(rgba);
    astcenc_image img{};
    img.dim_x = (unsigned int)width;
    img.dim_y = (unsigned int)height;
    img.dim_z = 1;
    img.data_type = ASTCENC_TYPE_U8;
    img.data = &slice;

    static const astcenc_swizzle swizzle{
        ASTCENC_SWZ_R, ASTCENC_SWZ_G, ASTCENC_SWZ_B, ASTCENC_SWZ_A
    };

    astcenc_error final_err = ASTCENC_SUCCESS;
    unsigned int threads = handle->thread_count;
    if (threads <= 1 || (width * height) < 4096)
    {
        final_err = astcenc_compress_image(handle->ctx, &img, &swizzle, out_blocks, (size_t)out_len, 0);
    }
    else
    {
        std::vector<astcenc_error> errs(threads, ASTCENC_SUCCESS);
        std::vector<std::thread> workers;
        workers.reserve(threads - 1);
        for (unsigned int t = 1; t < threads; t++)
        {
            workers.emplace_back([&, t]() {
                errs[t] = astcenc_compress_image(handle->ctx, &img, &swizzle, out_blocks, (size_t)out_len, t);
            });
        }
        errs[0] = astcenc_compress_image(handle->ctx, &img, &swizzle, out_blocks, (size_t)out_len, 0);
        for (auto& w : workers) w.join();
        for (unsigned int t = 0; t < threads; t++)
        {
            if (errs[t] != ASTCENC_SUCCESS) { final_err = errs[t]; break; }
        }
    }

    astcenc_compress_reset(handle->ctx);
    return (int)final_err;
}

COGVR_EXPORT void cogvr_astc_destroy(void* ptr)
{
    if (!ptr) return;
    auto* handle = static_cast<CogvrAstcHandle*>(ptr);
    if (handle->ctx)
        astcenc_context_free(handle->ctx);
    delete handle;
}

} // extern "C"
