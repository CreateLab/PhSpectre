#include <libraw/libraw.h>

#include <cstddef>
#include <cstdint>

#if defined(_WIN32)
#define PHRAW_API extern "C" __declspec(dllexport)
#else
#define PHRAW_API extern "C" __attribute__((visibility("default")))
#endif

namespace
{
constexpr int ExceptionCode = -1000;
constexpr int BadResultCode = -1001;
}

struct phraw_image
{
    libraw_processed_image_t* data;
};

PHRAW_API const char* phraw_version()
{
    return LibRaw::version();
}

PHRAW_API int phraw_identify(const void* data, size_t size, int* width, int* height)
{
    try
    {
        LibRaw raw;
        raw.imgdata.params.user_flip = 0;
        int rc = raw.open_buffer(data, size);
        if (rc != LIBRAW_SUCCESS) return rc;
        rc = raw.adjust_sizes_info_only();
        if (rc != LIBRAW_SUCCESS) return rc;
        *width = raw.imgdata.sizes.iwidth;
        *height = raw.imgdata.sizes.iheight;
        return LIBRAW_SUCCESS;
    }
    catch (...)
    {
        return ExceptionCode;
    }
}

PHRAW_API int phraw_develop(const void* data, size_t size, int half, int highQuality, phraw_image** image)
{
    *image = nullptr;
    try
    {
        LibRaw raw;
        auto& params = raw.imgdata.params;
        params.output_bps = 16;
        params.output_color = 1;
        params.no_auto_bright = 0;
        params.user_flip = 0;
        params.highlight = 2;
        params.half_size = half ? 1 : 0;

        int rc = raw.open_buffer(data, size);
        if (rc != LIBRAW_SUCCESS) return rc;
        rc = raw.unpack();
        if (rc != LIBRAW_SUCCESS) return rc;

        if (raw.imgdata.idata.filters == 9 && !highQuality) params.user_qual = 2;

        if (raw.imgdata.color.cam_mul[0] > 0) params.use_camera_wb = 1;
        else params.use_auto_wb = 1;

        rc = raw.dcraw_process();
        if (rc != LIBRAW_SUCCESS) return rc;

        int error = 0;
        libraw_processed_image_t* mem = raw.dcraw_make_mem_image(&error);
        if (mem == nullptr) return error != 0 ? error : LIBRAW_UNSPECIFIED_ERROR;

        const size_t expected = static_cast<size_t>(mem->width) * mem->height * 3 * sizeof(uint16_t);
        if (mem->type != LIBRAW_IMAGE_BITMAP || mem->colors != 3 || mem->bits != 16 ||
            mem->width == 0 || mem->height == 0 || mem->data_size < expected)
        {
            LibRaw::dcraw_clear_mem(mem);
            return BadResultCode;
        }

        *image = new phraw_image{mem};
        return LIBRAW_SUCCESS;
    }
    catch (...)
    {
        return ExceptionCode;
    }
}

PHRAW_API int phraw_width(const phraw_image* image)
{
    return image->data->width;
}

PHRAW_API int phraw_height(const phraw_image* image)
{
    return image->data->height;
}

PHRAW_API const uint16_t* phraw_pixels(const phraw_image* image)
{
    return reinterpret_cast<const uint16_t*>(image->data->data);
}

PHRAW_API void phraw_release(phraw_image* image)
{
    if (image == nullptr) return;
    LibRaw::dcraw_clear_mem(image->data);
    delete image;
}
