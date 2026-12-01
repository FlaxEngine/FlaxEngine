// Copyright (c) Wojciech Figat. All rights reserved.

#if COMPILE_WITH_TEXTURE_TOOL && COMPILE_WITH_STB

#include "TextureTool.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Math/Color32.h"
#include "Engine/Core/Math/Vector2.h"
#include "Engine/Core/Config/GraphicsSettings.h"
#include "Engine/Serialization/FileWriteStream.h"
#include "Engine/Graphics/RenderTools.h"
#include "Engine/Graphics/Textures/TextureData.h"
#include "Engine/Graphics/PixelFormatSampler.h"
#include "Engine/Graphics/PixelFormatExtensions.h"
#include "Engine/Utilities/AnsiPathTempFile.h"
#include "Engine/Scripting/Enums.h"
#include "Engine/Platform/File.h"
#include "Engine/Platform/MessageBox.h"
#if USE_EDITOR
#include "Engine/Threading/JobSystem.h"
#endif

#define STBI_ASSERT(x) ASSERT(x)
#define STBI_MALLOC(sz) Allocator::Allocate(sz)
#define STBI_REALLOC(p, newsz) AllocatorExt::Realloc(p, newsz)
#define STBI_REALLOC_SIZED(p, oldsz, newsz) AllocatorExt::Realloc(p, oldsz, newsz)
#define STBI_FREE(p) Allocator::Free(p)
#define STBI_NO_PSD
#define STBI_NO_PIC
#define STBI_NO_PNM
#define STBI_NO_FAILURE_STRINGS
#define STBI_NO_STDIO
#define STB_IMAGE_IMPLEMENTATION
#include <ThirdParty/stb/stb_image.h>

#define STBIW_ASSERT(x) ASSERT(x)
#define STBIW_MALLOC(sz) Allocator::Allocate(sz)
#define STBIW_REALLOC(p, newsz) AllocatorExt::Realloc(p, newsz)
#define STBIW_REALLOC_SIZED(p, oldsz, newsz) AllocatorExt::Realloc(p, oldsz, newsz)
#define STBIW_FREE(p) Allocator::Free(p)
#define STB_IMAGE_WRITE_IMPLEMENTATION
#include <ThirdParty/stb/stb_image_write.h>

#define STBIR_ASSERT(x) ASSERT(x)
#define STBIR_MALLOC(sz, c) Allocator::Allocate(sz)
#define STBIR_FREE(p, c) Allocator::Free(p)
#define STB_IMAGE_RESIZE_IMPLEMENTATION
#include <ThirdParty/stb/stb_image_resize.h>

#define STBD_ABS(i) Math::Abs(i)
#define STBD_FABS(x) Math::Abs(x)
#define STB_DXT_IMPLEMENTATION
#include <ThirdParty/stb/stb_dxt.h>

#if USE_EDITOR
// Import ddspp library
#include <ThirdParty/ddspp/ddspp.h>

// Compression libs for Editor
#include <ThirdParty/detex/detex.h>
#include <ThirdParty/bc7enc16/bc7enc16.h>
#define BC6H_ENC_IMPLEMENTATION
#if PLATFORM_SIMD_F16C
#define BC6H_SSE_INTRINSICS
#elif PLATFORM_SIMD_NEON
//#define BC6H_ARM_NEON_INTRINSICS // TODO: fix those and test on macOS
#endif
#include <ThirdParty/bc6h_enc/bc6h_enc.h>
#include "Engine/Core/Math/Half.h"

// Import tinyexr library
// Source: https://github.com/syoyo/tinyexr
#define TINYEXR_IMPLEMENTATION
#define TINYEXR_USE_MINIZ 1
#define TINYEXR_USE_STB_ZLIB 0
#define TINYEXR_USE_THREAD 0
#define TINYEXR_USE_OPENMP 0
#undef min
#undef max
#include <ThirdParty/tinyexr/tinyexr.h>
#endif

#undef MessageBox

static void stbWrite(void* context, void* data, int size)
{
    auto file = (FileWriteStream*)context;
    file->WriteBytes(data, (uint32)size);
}

#if USE_EDITOR
static TextureData const* stbDecompress(const TextureData& textureData, TextureData& decompressed)
{
    if (!PixelFormatExtensions::IsCompressed(textureData.Format))
        return &textureData;
    const bool srgb = PixelFormatExtensions::IsSRGB(textureData.Format);
    int32 pixelSize, blockSize;
    switch (textureData.Format)
    {
    case PixelFormat::BC4_UNorm:
        decompressed.Format = PixelFormat::R8_UNorm;
        pixelSize = 1;
        break;
    case PixelFormat::BC5_UNorm:
        decompressed.Format = PixelFormat::R8G8_UNorm;
        pixelSize = 2;
        break;
    case PixelFormat::BC6H_Typeless:
    case PixelFormat::BC6H_Uf16:
    case PixelFormat::BC6H_Sf16:
        decompressed.Format = PixelFormat::R16G16B16A16_Float;
        pixelSize = 8;
        break;
    default:
        decompressed.Format = srgb ? PixelFormat::R8G8B8A8_UNorm_sRGB : PixelFormat::R8G8B8A8_UNorm;
        pixelSize = 4;
        break;
    }
    decompressed.Width = textureData.Width;
    decompressed.Height = textureData.Height;
    decompressed.Depth = textureData.Depth;
    decompressed.Items.Resize(textureData.Items.Count());

    typedef bool (*detexDecompressBlockFuncType)(const uint8_t* bitstring, uint32_t mode_mask, uint32_t flags, uint8_t* pixel_buffer);
    detexDecompressBlockFuncType detexDecompressBlockFunc;
    switch (textureData.Format)
    {
    case PixelFormat::BC1_UNorm:
    case PixelFormat::BC1_UNorm_sRGB:
        detexDecompressBlockFunc = detexDecompressBlockBC1;
        blockSize = 8;
        break;
    case PixelFormat::BC2_UNorm:
    case PixelFormat::BC2_UNorm_sRGB:
        detexDecompressBlockFunc = detexDecompressBlockBC2;
        blockSize = 16;
        break;
    case PixelFormat::BC3_UNorm:
    case PixelFormat::BC3_UNorm_sRGB:
        detexDecompressBlockFunc = detexDecompressBlockBC3;
        blockSize = 16;
        break;
    case PixelFormat::BC4_UNorm:
        detexDecompressBlockFunc = detexDecompressBlockRGTC1;
        blockSize = 8;
        break;
    case PixelFormat::BC5_UNorm:
        detexDecompressBlockFunc = detexDecompressBlockRGTC2;
        blockSize = 16;
        break;
    case PixelFormat::BC6H_Typeless:
    case PixelFormat::BC6H_Uf16:
        detexDecompressBlockFunc = detexDecompressBlockBPTC_FLOAT;
        blockSize = 16;
        break;
    case PixelFormat::BC6H_Sf16:
        detexDecompressBlockFunc = detexDecompressBlockBPTC_SIGNED_FLOAT;
        blockSize = 16;
        break;
    case PixelFormat::BC7_UNorm:
    case PixelFormat::BC7_UNorm_sRGB:
        detexDecompressBlockFunc = detexDecompressBlockBPTC;
        blockSize = 16;
        break;
    default:
        LOG(Warning, "Texture data format {0} is not supported by detex library.", ScriptingEnum::ToString(textureData.Format));
        return nullptr;
    }

    uint8 blockBuffer[DETEX_MAX_BLOCK_SIZE];
    for (int32 itemIndex = 0; itemIndex < textureData.Items.Count(); itemIndex++)
    {
        const auto& srcItem = textureData.Items[itemIndex];
        auto& dstItem = decompressed.Items[itemIndex];
        dstItem.Mips.Resize(srcItem.Mips.Count());

        for (int32 mipIndex = 0; mipIndex < srcItem.Mips.Count(); mipIndex++)
        {
            const auto& srcMip = srcItem.Mips[mipIndex];
            auto& dstMip = dstItem.Mips[mipIndex];
            int mipWidth = Math::Max(1, textureData.Width  >> mipIndex);
            int mipHeight = Math::Max(1, textureData.Height >> mipIndex);
            int blocksWidth = (mipWidth + 3) / 4;
            int blocksHeight = (mipHeight + 3) / 4;

            dstMip.RowPitch = mipWidth * pixelSize;
            dstMip.Lines = mipHeight;
            dstMip.DepthPitch = dstMip.RowPitch * mipHeight;
            dstMip.Data.Allocate(dstMip.DepthPitch);
            byte* decompressedBytes = dstMip.Data.Get();
            const byte* blocksBytes = srcMip.Data.Get();

            // Decompress block by block
            for (int32 by = 0; by < blocksHeight; by++)
            {
                int32 rows = (by * 4 + 3 >= mipHeight) ? (mipHeight - by * 4) : 4;
                for (int32 bx = 0; bx < blocksWidth; bx++)
                {
                    int32 columns = (bx * 4 + 3 >= mipWidth) ? (mipWidth - bx * 4) : 4;
                    const byte* block = blocksBytes + by * srcMip.RowPitch + bx * blockSize;
                    if (!detexDecompressBlockFunc(block, DETEX_MODE_MASK_ALL, 0, blockBuffer))
                        memset(blockBuffer, 0, DETEX_MAX_BLOCK_SIZE);
                    else if (detexDecompressBlockFunc == detexDecompressBlockBPTC_FLOAT)
                    {
                        // Put back missing alpha
                        for (int i = 0; i < 16; i++)
                        {
                            Half4 p = *(Half4*)&blockBuffer[i * 8];
                            p.W = Float16Compressor::Compress(1.0f);
                            *(Half4*)&blockBuffer[i * 8] = p;
                        }
                    }
                    uint8* pixels = decompressedBytes + (by * 4) * mipWidth * pixelSize + (bx * 4) * pixelSize;
                    for (int32 row = 0; row < rows; row++)
                        memcpy(pixels + row * mipWidth * pixelSize, blockBuffer + row * 4 * pixelSize, columns * pixelSize);
                }
            }
        }
    }

    return &decompressed;
}

#endif

bool TextureTool::ExportTextureStb(ImageType type, const StringView& path, const TextureData& textureData)
{
    if (textureData.GetArraySize() != 1)
    {
        LOG(Warning, "Exporting texture arrays and cubemaps is not supported.");
    }
    TextureData const* texture = &textureData;

#if USE_EDITOR
    // Handle compressed textures
    TextureData decompressed;
    texture = stbDecompress(textureData, decompressed);
    if (!texture)
        return true;
#endif

    // Convert into RGBA8
    const auto sampler = PixelFormatSampler::Get(texture->Format);
    if (sampler == nullptr)
    {
        LOG(Warning, "Texture data format {0} is not supported.", ScriptingEnum::ToString(textureData.Format));
        return true;
    }
    const auto srcData = texture->GetData(0, 0);
    const int comp = 4;
    Array<byte> data;
    bool sRGB = PixelFormatExtensions::IsSRGB(texture->Format);
    if (type == ImageType::HDR)
    {
        data.Resize(sizeof(float) * comp * texture->Width * texture->Height);
        auto ptr = (Float4*)data.Get();
        for (int32 y = 0; y < texture->Height; y++)
        {
            for (int32 x = 0; x < texture->Width; x++)
            {
                Color color = sampler->SamplePoint(srcData->Data.Get(), x, y, srcData->RowPitch);
                if (sRGB)
                    color = Color::SrgbToLinear(color);
                *(ptr + x + y * texture->Width) = color.ToFloat4();
            }
        }
    }
    else
    {
        data.Resize(sizeof(Color32) * comp * texture->Width * texture->Height);
        auto ptr = (Color32*)data.Get();
        for (int32 y = 0; y < texture->Height; y++)
        {
            for (int32 x = 0; x < texture->Width; x++)
            {
                Color color = sampler->SamplePoint(srcData->Data.Get(), x, y, srcData->RowPitch);
                if (sRGB)
                    color = Color::SrgbToLinear(color);
                *(ptr + x + y * texture->Width) = Color32(color);
            }
        }
    }

    const auto file = FileWriteStream::Open(path);
    if (!file)
    {
        LOG(Warning, "Failed to open file.");
        return true;
    }

    stbi__write_context s;
    s.func = stbWrite;
    s.context = file;

    int32 result = 99;
    switch (type)
    {
    case ImageType::BMP:
        result = stbi_write_bmp_core(&s, texture->Width, texture->Height, comp, data.Get());
        break;
    case ImageType::JPEG:
        result = stbi_write_jpg_core(&s, texture->Width, texture->Height, comp, data.Get(), 90);
        break;
    case ImageType::TGA:
        result = stbi_write_tga_core(&s, texture->Width, texture->Height, comp, data.Get());
        break;
    case ImageType::HDR:
        result = stbi_write_hdr_core(&s, texture->Width, texture->Height, comp, (float*)data.Get());
        break;
    case ImageType::PNG:
    {
        int32 ptrSize = 0;
        const auto ptr = stbi_write_png_to_mem(data.Get(), 0, texture->Width, texture->Height, comp, &ptrSize);
        if (ptr)
        {
            file->WriteBytes(ptr, ptrSize);
            STBIW_FREE(ptr);
            result = 0;
        }
        else
        {
            result = 99;
        }
        break;
    }
    case ImageType::GIF:
        MessageBox::Show(TEXT("GIF format is not supported."), TEXT("Export warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "GIF format is not supported.");
        break;
    case ImageType::TIFF:
        MessageBox::Show(TEXT("TIFF format is not supported."), TEXT("Export warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "GIF format is not supported.");
        break;
    case ImageType::DDS:
        MessageBox::Show(TEXT("DDS format is not supported."), TEXT("Export warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "DDS format is not supported.");
        break;
    case ImageType::RAW:
        MessageBox::Show(TEXT("RAW format is not supported."), TEXT("Export warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "RAW format is not supported.");
        break;
    case ImageType::EXR:
        MessageBox::Show(TEXT("EXR format is not supported."), TEXT("Export warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "EXR format is not supported.");
        break;
    default:
        MessageBox::Show(TEXT("Unknown format."), TEXT("Export warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "Unknown format.");
        break;
    }

    if (result != 0)
    {
        LOG(Warning, "Saving texture failed. Error from stb library: {0}", result);
    }

    file->Close();
    Delete(file);

    return result != 0;
}

bool TextureTool::ImportTextureStb(ImageType type, Span<byte> bytes, TextureData& textureData, bool& hasAlpha)
{
    switch (type)
    {
    case ImageType::PNG:
    case ImageType::BMP:
    case ImageType::GIF:
    case ImageType::JPEG:
    case ImageType::HDR:
    case ImageType::TGA:
    {
        int width, height, components;
        stbi_uc* stbData = stbi_load_from_memory(bytes.Get(), bytes.Length(), &width, &height, &components, 4);
        if (!stbData)
        {
            LOG(Warning, "Failed to load image. {0}", String(stbi_failure_reason()));
            return false;
        }

        // Setup texture data
        textureData.Width = width;
        textureData.Height = height;
        textureData.Depth = 1;
        textureData.Format = PixelFormat::R8G8B8A8_UNorm;
        textureData.Items.Resize(1);
        textureData.Items[0].Mips.Resize(1);
        auto& mip = textureData.Items[0].Mips[0];
        mip.RowPitch = sizeof(Color32) * width;
        mip.DepthPitch = mip.RowPitch * height;
        mip.Lines = height;
        mip.Data.Copy(stbData, mip.DepthPitch);

#if USE_EDITOR
        // Detect alpha channel usage
        auto ptrAlpha = (Color32*)mip.Data.Get();
        for (int32 y = 0; y < height && !hasAlpha; y++)
        {
            for (int32 x = 0; x < width && !hasAlpha; x++)
            {
                hasAlpha |= ptrAlpha->A < 255;
                ptrAlpha++;
            }
        }
#endif
        stbi_image_free(stbData);
        break;
    }
    case ImageType::RAW:
    {
        // Assume 16-bit, grayscale .RAW file in little-endian byte order

        // Check size
        const auto size = (int32)Math::Sqrt(bytes.Length() / 2.0f);
        if (bytes.Length() != size * size * 2)
        {
            LOG(Warning, "Invalid RAW file data size or format. Use 16-bit .RAW file in little-endian byte order (square dimensions).");
            return true;
        }

        // Setup texture data
        textureData.Width = size;
        textureData.Height = size;
        textureData.Depth = 1;
        textureData.Format = PixelFormat::R16_UNorm;
        textureData.Items.Resize(1);
        textureData.Items[0].Mips.Resize(1);
        auto& mip = textureData.Items[0].Mips[0];
        mip.RowPitch = bytes.Length() / size;
        mip.DepthPitch = bytes.Length();
        mip.Lines = size;
        mip.Data.Copy(bytes);

        break;
    }
    case ImageType::EXR:
    {
#if USE_EDITOR
        // Load exr file
        float* pixels;
        int width, height;
        const char* err = nullptr;
        int ret = LoadEXRFromMemory(&pixels, &width, &height, bytes.Get(), bytes.Length(), &err);
        if (ret != TINYEXR_SUCCESS)
        {
            if (err)
            {
                LOG_STR(Warning, String(err));
                FreeEXRErrorMessage(err);
            }
            return true;
        }
        
        // Setup texture data
        textureData.Width = width;
        textureData.Height = height;
        textureData.Depth = 1;
        textureData.Format = PixelFormat::R32G32B32A32_Float;
        textureData.Items.Resize(1);
        textureData.Items[0].Mips.Resize(1);
        auto& mip = textureData.Items[0].Mips[0];
        mip.RowPitch = width * sizeof(Float4);
        mip.DepthPitch = mip.RowPitch * height;
        mip.Lines = height;
        mip.Data.Copy((const byte*)pixels, mip.DepthPitch);

        free(pixels);
#else
        MessageBox::Show(TEXT("EXR format is not supported."), TEXT("Import warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "EXR format is not supported.");
#endif
        break;
    }
    case ImageType::DDS:
    {
#if USE_EDITOR
        // Load image as stream of bytes
        const unsigned char* ddsData = static_cast<const unsigned char*>(bytes.Get());

        // Decode header and get pointer to initial data
        ddspp::Descriptor desc;
        if (ddspp::decode_header(ddsData, desc) != ddspp::Success)
        {
            MessageBox::Show(TEXT("Failed to decode DDS file."), TEXT("Import warning"), 
                MessageBoxButtons::OK, MessageBoxIcon::Warning);
            LOG(Warning, "Failed to decode DDS file.");
            return true;
        }
        const unsigned char* initialData = ddsData + desc.headerSize;

        // Setup texture data
        textureData.Width = desc.width;
        textureData.Height = desc.height;
        textureData.Depth = desc.depth;
        switch (desc.format)
        {
        case ddspp::BC1_UNORM:
            textureData.Format = PixelFormat::BC1_UNorm;
            break;
        case ddspp::BC1_UNORM_SRGB:
            textureData.Format = PixelFormat::BC1_UNorm_sRGB;
            break;
        case ddspp::BC2_UNORM:
            textureData.Format = PixelFormat::BC2_UNorm;
            break;
        case ddspp::BC2_UNORM_SRGB:
            textureData.Format = PixelFormat::BC2_UNorm_sRGB;
            break;
        case ddspp::BC3_UNORM:
            textureData.Format = PixelFormat::BC3_UNorm;
            break;
        case ddspp::BC3_UNORM_SRGB:
            textureData.Format = PixelFormat::BC3_UNorm_sRGB;
            break;
        case ddspp::BC4_UNORM:
            textureData.Format = PixelFormat::BC4_UNorm;
            break;
        case ddspp::BC5_UNORM:
            textureData.Format = PixelFormat::BC5_UNorm;
            break;
        case ddspp::BC6H_UF16:
            textureData.Format = PixelFormat::BC6H_Uf16;
            break;
        case ddspp::BC6H_SF16:
            textureData.Format = PixelFormat::BC6H_Sf16;
            break;
        case ddspp::BC7_UNORM:
            textureData.Format = PixelFormat::BC7_UNorm;
            break;
        case ddspp::BC7_UNORM_SRGB:
            textureData.Format = PixelFormat::BC7_UNorm_sRGB;
            break;
        case ddspp::R8G8B8A8_UNORM:
            textureData.Format = PixelFormat::R8G8B8A8_UNorm;
            break;
        case ddspp::R8G8B8A8_UNORM_SRGB:
            textureData.Format = PixelFormat::R8G8B8A8_UNorm_sRGB;
            break;
        default:
            LOG(Warning, "Unsupported DDS format {}.", (int32)desc.format);
            return true;
        }
        int32 slicesPerItem = desc.type == ddspp::Cubemap ? 6 : (desc.type == ddspp::Texture3D ? desc.depth : 1);
        textureData.Items.Resize(slicesPerItem * desc.arraySize);

        for (int32 itemIndex = 0; itemIndex < textureData.Items.Count(); itemIndex++)
        {
            auto& item = textureData.Items[itemIndex];
            item.Mips.Resize(desc.numMips);
            for (int32 mipIndex = 0; mipIndex < (int32)desc.numMips; mipIndex++)
            {
                auto& mip = item.Mips[mipIndex];
                mip.RowPitch = ddspp::get_row_pitch(desc, mipIndex);
                mip.Lines = ddspp::get_height_pixels_blocks(desc, mipIndex);
                mip.DepthPitch = mip.RowPitch * mip.Lines;
                int32 offset = ddspp::get_offset(desc, mipIndex, itemIndex);
                mip.Data.Copy(initialData + offset, mip.DepthPitch);
            }
        }
#else
        MessageBox::Show(TEXT("DDS format is not supported."), TEXT("Import warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "DDS format is not supported.");
#endif
        break;
    }
    case ImageType::TIFF:
        MessageBox::Show(TEXT("TIFF format is not supported."), TEXT("Import warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "TIFF format is not supported.");
        break;
    default:
        MessageBox::Show(TEXT("Unknown format."), TEXT("Import warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
        LOG(Warning, "Unknown format.");
        return true;
    }

    return false;
}

bool TextureTool::ImportTextureStb(ImageType type, Span<byte> bytes, TextureData& textureData, const Options& options, String& errorMsg, bool& hasAlpha)
{
    // Load image data
    if (type == ImageType::Internal)
    {
        if (!options.InternalLoad.IsBinded() || options.InternalLoad(textureData))
            return true;
        if (options.FlipY)
        {
            // TODO: impl this
            errorMsg = TEXT("Flipping images imported from Internal source is not supported by stb.");
            return true;
        }
    }
    else
    {
        stbi_set_flip_vertically_on_load_thread(options.FlipY);
        bool failed = ImportTextureStb(type, bytes, textureData, hasAlpha);
        stbi_set_flip_vertically_on_load_thread(false);
        if (failed)
        {
            return true;
        }
    }

    // Use two data containers for texture importing for more optimized performance
    TextureData textureDataTmp;
    TextureData* textureDataSrc = &textureData;
    TextureData* textureDataDst = &textureDataTmp;

    // Check if resize source image
    const int32 sourceWidth = textureData.Width;
    const int32 sourceHeight = textureData.Height;
    int32 width = Math::Clamp(options.Resize ? options.SizeX : static_cast<int32>(sourceWidth * options.Scale), 1, options.MaxSize);
    int32 height = Math::Clamp(options.Resize ? options.SizeY : static_cast<int32>(sourceHeight * options.Scale), 1, options.MaxSize);
    if (sourceWidth != width || sourceHeight != height)
    {
        // During resizing we need to keep texture aspect ratio
        if (options.KeepAspectRatio)
        {
            const float aspectRatio = static_cast<float>(sourceWidth) / sourceHeight;
            if (width >= height)
                height = Math::CeilToInt(width / aspectRatio);
            else
                width = Math::CeilToInt(height / aspectRatio);
        }

        // Resize source texture
        LOG(Info, "Resizing texture from {0}x{1} to {2}x{3}.", sourceWidth, sourceHeight, width, height);
        if (ResizeStb(*textureDataDst, *textureDataSrc, width, height))
        {
            errorMsg = String::Format(TEXT("Cannot resize texture."));
            return true;
        }
        ::Swap(textureDataSrc, textureDataDst);
    }

    // Check mip levels
    bool isPowerOfTwo = Math::IsPowerOfTwo(width) && Math::IsPowerOfTwo(height);
    int32 sourceMipLevels = textureDataSrc->GetMipLevels();
    bool hasSourceMipLevels = isPowerOfTwo && sourceMipLevels > 1;
    bool useMipLevels = isPowerOfTwo && (options.GenerateMipMaps || hasSourceMipLevels) && (width > 1 || height > 1);
    int32 mipLevels = MipLevelsCount(width, height, useMipLevels);
    if (useMipLevels && !options.GenerateMipMaps && mipLevels != sourceMipLevels)
    {
        errorMsg = String::Format(TEXT("Imported texture has not full mip chain, loaded mips count: {0}, expected: {1}"), sourceMipLevels, mipLevels);
        return true;
    }
    if (options.GenerateMipMaps && !isPowerOfTwo)
    {
        LOG(Warning, "Cannot generate mip maps for texture that size is not power of two ({}x{}). Use Resize or Max Size to change dimensions.", width, height);
    }

    // Decompress if texture is compressed (next steps need decompressed input data, for eg. mip maps generation or format changing)
    if (PixelFormatExtensions::IsCompressed(textureDataSrc->Format))
    {
#if USE_EDITOR
        if (!stbDecompress(*textureDataSrc, *textureDataDst))
        {
            MessageBox::Show(TEXT("Cannot decompress texture."), TEXT("Import warning"), MessageBoxButtons::OK, MessageBoxIcon::Warning);
            errorMsg = String::Format(TEXT("Cannot decompress texture. Compressed format: {0}."), ScriptingEnum::ToString(textureDataSrc->Format));
            return true;
        }
        ::Swap(textureDataSrc, textureDataDst);
#endif
    }

    // Import as sRGB data for Linear color space
    if (options.sRGB && !GraphicsSettings::Get()->GammaColorSpace)
    {
        textureData.Format = PixelFormatExtensions::TosRGB(textureData.Format);
    }

    // Process texture
    if (options.FlipX || options.InvertRedChannel || options.InvertGreenChannel || options.InvertBlueChannel || options.InvertAlphaChannel || options.ReconstructZChannel)
    {
        if (auto sampler = PixelFormatSampler::Get(textureDataSrc->Format))
        {
            if (options.FlipX)
            {
                *textureDataDst = *textureDataSrc;
                for (int32 itemIndex = 0; itemIndex < textureDataSrc->Items.Count(); itemIndex++)
                {
                    auto& srcItem = textureDataSrc->Items[itemIndex];
                    auto& dstItem = textureDataDst->Items[itemIndex];
                    for (int32 mipIndex = 0; mipIndex < srcItem.Mips.Count(); mipIndex++)
                    {
                        auto& srcMip = srcItem.Mips[mipIndex];
                        auto& dstMip = dstItem.Mips[mipIndex];
                        for (int32 y = 0; y < height; y++)
                        {
                            for (int32 x = 0; x < width; x++)
                            {
                                Color c = sampler->SamplePoint(srcMip.Data.Get(), x, y, dstMip.RowPitch);
                                sampler->Store(dstMip.Data.Get(), height - x - 1, y, dstMip.RowPitch, c);
                            }
                        }
                    }
                }
                ::Swap(textureDataSrc, textureDataDst);
            }
            else if (options.InvertRedChannel || options.InvertGreenChannel || options.InvertBlueChannel || options.InvertAlphaChannel || options.ReconstructZChannel)
            {
                const Color invertMask(options.InvertRedChannel, options.InvertGreenChannel, options.InvertBlueChannel, options.InvertAlphaChannel);
                const Color invertMaskInv = Color::White - invertMask;
                for (auto& item : textureDataSrc->Items)
                {
                    for (auto& mip : item.Mips)
                    {
                        for (int32 y = 0; y < height; y++)
                        {
                            for (int32 x = 0; x < width; x++)
                            {
                                Color c = sampler->SamplePoint(mip.Data.Get(), x, y, mip.RowPitch);
                                c = c * invertMaskInv + (Color::White - c) * invertMask;
                                if (options.ReconstructZChannel)
                                {
                                    Float2 xy(c.R, c.G);
                                    c.B = Math::Sqrt(Math::Saturate(1.0f - Float2::Dot(xy, xy)));
                                }
                                sampler->Store(mip.Data.Get(), x, y, mip.RowPitch, c);
                            }
                        }
                    }
                }
            }
        }
        else
        {
            LOG(Warning, "Cannot edit texture of format: {}.", ScriptingEnum::ToString(textureDataSrc->Format));
        }
    }

    // Generate mip maps chain
    int32 arraySize = (int32)textureDataSrc->GetArraySize();
    if (useMipLevels && options.GenerateMipMaps)
    {
        for (int32 arrayIndex = 0; arrayIndex < arraySize; arrayIndex++)
        {
            auto& slice = textureDataSrc->Items[arrayIndex];
            slice.Mips.Resize(mipLevels);
            for (int32 mipIndex = 1; mipIndex < mipLevels; mipIndex++)
            {
                const auto& srcMip = slice.Mips[mipIndex - 1];
                auto& dstMip = slice.Mips[mipIndex];
                auto dstMipWidth = Math::Max(textureDataSrc->Width >> mipIndex, 1);
                auto dstMipHeight = Math::Max(textureDataSrc->Height >> mipIndex, 1);
                if (ResizeStb(textureDataSrc->Format, dstMip, srcMip, dstMipWidth, dstMipHeight))
                {
                    errorMsg = TEXT("Failed to generate mip texture.");
                    return true;
                }
            }
        }
    }

    // Preserve mipmap alpha coverage (if requested)
    if (PixelFormatExtensions::HasAlpha(textureDataSrc->Format) && options.PreserveAlphaCoverage && useMipLevels)
    {
        // TODO: implement alpha coverage preserving
        // Reference: https://the-witness.net/news/2010/09/computing-alpha-mipmaps/
        // DirectXTex: https://github.com/microsoft/DirectXTex/blob/ec66b78b37389e8373a8e14ccc3cd29be94146b3/DirectXTex/DirectXTexMipmaps.cpp#L289
        errorMsg = TEXT("Importing textures with alpha coverage preserving is not supported on this platform.");
        return true;
    }

    // Compress mip maps or convert image
    PixelFormat targetFormat = ToPixelFormat(options.Type, width, height, options.Compress);
    if (options.sRGB)
        targetFormat = PixelFormatExtensions::TosRGB(targetFormat);
    if (targetFormat != textureDataSrc->Format)
    {
        if (ConvertStb(*textureDataDst, *textureDataSrc, targetFormat))
        {
            errorMsg = String::Format(TEXT("Cannot convert/compress texture."));
            return true;
        }
        ::Swap(textureDataSrc, textureDataDst);
    }

    // Copy data to the output if not in the result container
    if (textureDataSrc != &textureData)
    {
        textureData = textureDataTmp;
    }

    return false;
}

bool TextureTool::ConvertStb(TextureData& dst, const TextureData& src, const PixelFormat dstFormat)
{
    TextureData const* textureData = &src;

#if USE_EDITOR
    // Handle compressed textures
    TextureData decompressed;
    textureData = stbDecompress(src, decompressed);
    if (!textureData)
        return true;
#endif

    // Setup
    auto arraySize = textureData->GetArraySize();
    dst.Width = textureData->Width;
    dst.Height = textureData->Height;
    dst.Depth = textureData->Depth;
    dst.Format = dstFormat;
    dst.Items.Resize(arraySize, false);
    auto formatSize = PixelFormatExtensions::SizeInBytes(textureData->Format);
    auto components = PixelFormatExtensions::ComputeComponentsCount(textureData->Format);
    auto sampler = PixelFormatSampler::Get(textureData->Format);
    if (!sampler)
    {
        LOG(Warning, "Cannot convert image. Unsupported format {0}", ScriptingEnum::ToString(textureData->Format));
        return true;
    }

#if USE_EDITOR
    if (PixelFormatExtensions::IsCompressedBC(dstFormat))
    {
        int32 bytesPerBlock;
        switch (dstFormat)
        {
        case PixelFormat::BC1_UNorm:
        case PixelFormat::BC1_UNorm_sRGB:
        case PixelFormat::BC4_UNorm:
            bytesPerBlock = 8;
            break;
        case PixelFormat::BC3_UNorm:
        case PixelFormat::BC3_UNorm_sRGB:
        case PixelFormat::BC5_UNorm:
        case PixelFormat::BC6H_Typeless:
        case PixelFormat::BC6H_Uf16:
        case PixelFormat::BC6H_Sf16:
        case PixelFormat::BC7_UNorm:
        case PixelFormat::BC7_UNorm_sRGB:
            bytesPerBlock = 16;
            break;
        default:
            LOG(Warning, "Cannot compress image. Unsupported format {0}", ScriptingEnum::ToString(dstFormat));
            return true;
        }
        bool isDstSRGB = PixelFormatExtensions::IsSRGB(dstFormat);
        bool isSrcOpaque = !PixelFormatExtensions::HasAlpha(src.Format);

        // bc7enc init
        bc7enc16_compress_block_params params;
        if (dstFormat == PixelFormat::BC7_UNorm || dstFormat == PixelFormat::BC7_UNorm_sRGB)
        {
            bc7enc16_compress_block_init();
            bc7enc16_compress_block_params_init(&params);
        }

        // Compress all array slices
        for (int32 arrayIndex = 0; arrayIndex < arraySize; arrayIndex++)
        {
            const auto& srcSlice = textureData->Items[arrayIndex];
            auto& dstSlice = dst.Items[arrayIndex];
            auto mipLevels = srcSlice.Mips.Count();
            dstSlice.Mips.Resize(mipLevels, false);

            // Compress all mip levels
            for (int32 mipIndex = 0; mipIndex < mipLevels; mipIndex++)
            {
                const auto& srcMip = srcSlice.Mips[mipIndex];
                auto& dstMip = dstSlice.Mips[mipIndex];
                auto mipWidth = Math::Max(textureData->Width >> mipIndex, 1);
                auto mipHeight = Math::Max(textureData->Height >> mipIndex, 1);
                auto blocksWidth = Math::Max(Math::DivideAndRoundUp(mipWidth, 4), 1);
                auto blocksHeight = Math::Max(Math::DivideAndRoundUp(mipHeight, 4), 1);

                // Allocate memory
                dstMip.RowPitch = blocksWidth * bytesPerBlock;
                dstMip.DepthPitch = dstMip.RowPitch * blocksHeight;
                dstMip.Lines = blocksHeight;
                dstMip.Data.Allocate(dstMip.DepthPitch);

                // Compress texture
                Function<void(int32)> job = [&](int32 job) {
                    Color32 srcBlock[16];
                    Color srcBlockHDR[16];
                    int32 yBlock = job / blocksWidth;
                    int32 xBlock = job % blocksWidth;

                    // Sample source texture 4x4 block
                    auto srcMipData = srcMip.Data.Get();
                    for (int32 y = 0; y < 4; y++)
                    {
                        for (int32 x = 0; x < 4; x++)
                        {
                            Color color = sampler->SamplePoint(srcMipData, Math::Min<int32>(xBlock * 4 + x, mipWidth - 1), Math::Min<int32>(yBlock * 4 + y, mipHeight - 1), srcMip.RowPitch);
                            if (isDstSRGB)
                                color = Color::LinearToSrgb(color);
                            if (isSrcOpaque)
                                color.A = 1.0f;
                            srcBlockHDR[y * 4 + x] = color;
                            srcBlock[y * 4 + x] = Color32(color);
                        }
                    }

                    // Compress block
                    byte* dstBlock = dstMip.Data.Get() + (yBlock * blocksWidth + xBlock) * bytesPerBlock;
                    switch (dstFormat)
                    {
                    case PixelFormat::BC1_UNorm:
                    case PixelFormat::BC1_UNorm_sRGB:
                        stb_compress_dxt_block(dstBlock, (byte*)&srcBlock, 0, STB_DXT_HIGHQUAL);
                        break;
                    case PixelFormat::BC3_UNorm:
                    case PixelFormat::BC3_UNorm_sRGB:
                        stb_compress_dxt_block(dstBlock, (byte*)&srcBlock, 1, STB_DXT_HIGHQUAL);
                        break;
                    case PixelFormat::BC4_UNorm:
                        for (int32 i = 1; i < 16; i++)
                            ((byte*)&srcBlock)[i] = srcBlock[i].R;
                        stb_compress_bc4_block(dstBlock, (byte*)&srcBlock);
                        break;
                    case PixelFormat::BC5_UNorm:
                        for (int32 i = 0; i < 16; i++)
                            ((uint16*)&srcBlock)[i] = srcBlock[i].R << 8 | srcBlock[i].G;
                        stb_compress_bc5_block(dstBlock, (byte*)&srcBlock);
                        break;
                    case PixelFormat::BC6H_Typeless:
                    case PixelFormat::BC6H_Uf16:
                        bc6h_enc::EncodeBC6HU(dstBlock, srcBlockHDR);
                        break;
                    case PixelFormat::BC6H_Sf16:
                        bc6h_enc::EncodeBC6HS(dstBlock, srcBlockHDR);
                        break;
                    case PixelFormat::BC7_UNorm:
                    case PixelFormat::BC7_UNorm_sRGB:
                        // TODO: use a different library for HDR BC7 compression (this one is LDR-only)
                        bc7enc16_compress_block(dstBlock, &srcBlock, &params);
                        break;
                    }
                };
                JobSystem::Execute(job, blocksHeight* blocksWidth);
            }
        }
    }
    else if (PixelFormatExtensions::IsCompressedASTC(dstFormat))
    {
#if COMPILE_WITH_ASTC
        if (ConvertAstc(dst, *textureData, dstFormat))
#else
        LOG(Error, "Missing ASTC texture format compression lib.");
#endif
        {
            return true;
        }
    }
    else if (dstFormat == PixelFormat::Basis)
    {
#if COMPILE_WITH_BASISU
        if (ConvertBasisUniversal(dst, *textureData))
#else
        LOG(Error, "Missing Basis Universal texture format compression lib.");
#endif
        {
            return true;
        }
    }
    else
#endif
    {
        int32 bytesPerPixel = PixelFormatExtensions::SizeInBytes(dstFormat);
        auto dstSampler = PixelFormatSampler::Get(dstFormat);
        if (!dstSampler)
        {
            LOG(Warning, "Cannot convert image. Unsupported format {0}", ScriptingEnum::ToString(dstFormat));
            return true;
        }

        // Convert all array slices
        for (int32 arrayIndex = 0; arrayIndex < arraySize; arrayIndex++)
        {
            const auto& srcSlice = textureData->Items[arrayIndex];
            auto& dstSlice = dst.Items[arrayIndex];
            auto mipLevels = srcSlice.Mips.Count();
            dstSlice.Mips.Resize(mipLevels, false);

            // Convert all mip levels
            for (int32 mipIndex = 0; mipIndex < mipLevels; mipIndex++)
            {
                const auto& srcMip = srcSlice.Mips[mipIndex];
                auto& dstMip = dstSlice.Mips[mipIndex];
                auto mipWidth = Math::Max(textureData->Width >> mipIndex, 1);
                auto mipHeight = Math::Max(textureData->Height >> mipIndex, 1);

                // Allocate memory
                dstMip.RowPitch = mipWidth * bytesPerPixel;
                dstMip.DepthPitch = dstMip.RowPitch * mipHeight;
                dstMip.Lines = mipHeight;
                dstMip.Data.Allocate(dstMip.DepthPitch);

                // Convert texture
                for (int32 y = 0; y < mipHeight; y++)
                {
                    for (int32 x = 0; x < mipWidth; x++)
                    {
                        // Sample source texture
                        Color color = sampler->SamplePoint(srcMip.Data.Get(), x, y, srcMip.RowPitch);

                        // Store destination texture
                        dstSampler->Store(dstMip.Data.Get(), x, y, dstMip.RowPitch, color);
                    }
                }
            }
        }
    }

    return false;
}

bool TextureTool::ResizeStb(PixelFormat format, TextureMipData& dstMip, const TextureMipData& srcMip, int32 dstMipWidth, int32 dstMipHeight)
{
    // Setup
    auto formatSize = PixelFormatExtensions::SizeInBytes(format);
    auto components = PixelFormatExtensions::ComputeComponentsCount(format);
    auto srcMipWidth = srcMip.RowPitch / formatSize;
    auto srcMipHeight = srcMip.DepthPitch / srcMip.RowPitch;
    auto sampler = PixelFormatSampler::Get(format);

    // Allocate memory
    dstMip.RowPitch = dstMipWidth * formatSize;
    dstMip.DepthPitch = dstMip.RowPitch * dstMipHeight;
    dstMip.Lines = dstMipHeight;
    dstMip.Data.Allocate(dstMip.DepthPitch);

    // Resize texture
    switch (format)
    {
    case PixelFormat::R8_Typeless:
    case PixelFormat::R8_SInt:
    case PixelFormat::R8_SNorm:
    case PixelFormat::R8G8_Typeless:
    case PixelFormat::R8G8_SInt:
    case PixelFormat::R8G8_SNorm:
    case PixelFormat::R8G8B8A8_Typeless:
    case PixelFormat::R8G8B8A8_UNorm:
    case PixelFormat::R8G8B8A8_UInt:
    case PixelFormat::R8G8B8A8_SNorm:
    case PixelFormat::R8G8B8A8_SInt:
    case PixelFormat::B8G8R8A8_UNorm:
    case PixelFormat::B8G8R8X8_Typeless:
    case PixelFormat::B8G8R8X8_UNorm:
    {
        if (!stbir_resize_uint8((const uint8*)srcMip.Data.Get(), srcMipWidth, srcMipHeight, srcMip.RowPitch, (uint8*)dstMip.Data.Get(), dstMipWidth, dstMipHeight, dstMip.RowPitch, components))
        {
            LOG(Warning, "Cannot resize image.");
            return true;
        }
        break;
    }
    case PixelFormat::R8G8B8A8_UNorm_sRGB:
    case PixelFormat::B8G8R8A8_UNorm_sRGB:
    case PixelFormat::B8G8R8X8_UNorm_sRGB:
    {
        auto alphaChannel = format == PixelFormat::B8G8R8X8_UNorm_sRGB ? STBIR_ALPHA_CHANNEL_NONE : 3;
        if (!stbir_resize_uint8_srgb((const uint8*)srcMip.Data.Get(), srcMipWidth, srcMipHeight, srcMip.RowPitch, (uint8*)dstMip.Data.Get(), dstMipWidth, dstMipHeight, dstMip.RowPitch, components, alphaChannel, 0))
        {
            LOG(Warning, "Cannot resize image.");
            return true;
        }
        break;
    }
    case PixelFormat::R32_Typeless:
    case PixelFormat::R32_Float:
    case PixelFormat::R32G32_Float:
    case PixelFormat::R32G32B32_Float:
    case PixelFormat::R32G32B32A32_Float:
    {
        if (!stbir_resize_float((const float*)srcMip.Data.Get(), srcMipWidth, srcMipHeight, srcMip.RowPitch, (float*)dstMip.Data.Get(), dstMipWidth, dstMipHeight, dstMip.RowPitch, components))
        {
            LOG(Warning, "Cannot resize image.");
            return true;
        }
        break;
    }
    default:
        if (sampler)
        {
            const Int2 srcSize(srcMipWidth, srcMipHeight);
            for (int32 y = 0; y < dstMipHeight; y++)
            {
                for (int32 x = 0; x < dstMipWidth; x++)
                {
                    const Float2 uv((float)x / dstMipWidth, (float)y / dstMipHeight);
                    Color color = sampler->SamplePoint(srcMip.Data.Get(), uv, srcSize, srcMip.RowPitch);
                    sampler->Store(dstMip.Data.Get(), x, y, dstMip.RowPitch, color);
                }
            }
            return false;
        }
        LOG(Warning, "Cannot resize image. Unsupported format {0}", ScriptingEnum::ToString(format));
        return true;
    }

    return false;
}

bool TextureTool::ResizeStb(TextureData& dst, const TextureData& src, int32 dstWidth, int32 dstHeight)
{
    // Setup
    auto arraySize = src.GetArraySize();
    dst.Width = dstWidth;
    dst.Height = dstHeight;
    dst.Depth = src.Depth;
    dst.Format = src.Format;
    dst.Items.Resize(arraySize, false);
    auto formatSize = PixelFormatExtensions::SizeInBytes(src.Format);
    auto components = PixelFormatExtensions::ComputeComponentsCount(src.Format);

    // Resize all array slices
    for (int32 arrayIndex = 0; arrayIndex < arraySize; arrayIndex++)
    {
        const auto& srcSlice = src.Items[arrayIndex];
        auto& dstSlice = dst.Items[arrayIndex];
        auto mipLevels = srcSlice.Mips.Count();
        dstSlice.Mips.Resize(mipLevels, false);

        // Resize all mip levels
        for (int32 mipIndex = 0; mipIndex < mipLevels; mipIndex++)
        {
            const auto& srcMip = srcSlice.Mips[mipIndex];
            auto& dstMip = dstSlice.Mips[mipIndex];
            auto srcMipWidth = srcMip.RowPitch / formatSize;
            auto srcMipHeight = srcMip.DepthPitch / srcMip.RowPitch;
            auto dstMipWidth = Math::Max(dstWidth >> mipIndex, 1);
            auto dstMipHeight = Math::Max(dstHeight >> mipIndex, 1);
            if (ResizeStb(src.Format, dstMip, srcMip, dstMipWidth, dstMipHeight))
                return true;
        }
    }

    return false;
}

#endif
