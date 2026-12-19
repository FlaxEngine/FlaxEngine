// Copyright (c) Wojciech Figat. All rights reserved.

#include <cstring>
#include "Engine/Core/ScopeExit.h"
#include "Engine/Core/Types/Guid.h"
#include "Engine/Core/Types/String.h"
#include "Engine/Engine/Globals.h"
#include "Engine/Platform/File.h"
#include "Engine/Platform/FileSystem.h"
#include "Engine/GraphicsDevice/Vulkan/VulkanPlatformBase.h"
#include <ThirdParty/catch2/catch.hpp>

#if GRAPHICS_API_VULKAN

namespace
{
    Array<byte> MakeBlob(byte fill, int32 size)
    {
        Array<byte> blob(size);
        for (int32 i = 0; i < size; i++)
            blob[i] = (byte)(fill + i);
        return blob;
    }

    VkPipelineCacheHeaderVersionOne MakeValidHeader()
    {
        VkPipelineCacheHeaderVersionOne header = {};
        header.headerSize = sizeof(VkPipelineCacheHeaderVersionOne);
        header.headerVersion = VK_PIPELINE_CACHE_HEADER_VERSION_ONE;
        header.vendorID = 0x10DE;
        header.deviceID = 0x2684;
        for (int32 i = 0; i < VK_UUID_SIZE; i++)
            header.pipelineCacheUUID[i] = (uint8_t)(i * 7 + 1);
        return header;
    }
}

TEST_CASE("Vulkan pipeline cache save/load")
{
    const String tempRoot = Globals::TemporaryFolder / (TEXT("VulkanCacheTest-") + Guid::New().ToString(Guid::FormatType::N));
    REQUIRE(!FileSystem::CreateDirectory(tempRoot));
    SCOPE_EXIT
    {
        FileSystem::DeleteDirectory(tempRoot, true);
    };

    SECTION("Save then load returns identical bytes")
    {
        const Array<byte> blob = MakeBlob(0x5A, 4096);
        REQUIRE(!VulkanPlatformBase::SaveCache(tempRoot, TEXT("RoundTrip.cache"), blob));
        REQUIRE(FileSystem::FileExists(tempRoot / TEXT("RoundTrip.cache")));
        CHECK(!FileSystem::FileExists(tempRoot / TEXT("RoundTrip.cache.tmp")));

        Array<byte> loaded;
        REQUIRE(VulkanPlatformBase::LoadCache(tempRoot, TEXT("RoundTrip.cache"), loaded));
        REQUIRE(loaded.Count() == blob.Count());
        CHECK(memcmp(loaded.Get(), blob.Get(), blob.Count()) == 0);
    }

    SECTION("Saving over an existing cache replaces it and leaves no temp file")
    {
        // Regression: SaveCache used to call FileSystem::MoveFile(tempPath, path) with the
        // destination and source arguments reversed. On Unix the temp file already exists as
        // the destination, so the move failed on every save: the live cache was never updated
        // and a stale .tmp file was left behind forever (and the old code deleted the live
        // cache before the failing move, destroying it).
        const Array<byte> first = MakeBlob(0x11, 1024);
        const Array<byte> second = MakeBlob(0xEE, 2048);
        REQUIRE(!VulkanPlatformBase::SaveCache(tempRoot, TEXT("Overwrite.cache"), first));
        REQUIRE(!VulkanPlatformBase::SaveCache(tempRoot, TEXT("Overwrite.cache"), second));

        CHECK(!FileSystem::FileExists(tempRoot / TEXT("Overwrite.cache.tmp")));

        Array<byte> loaded;
        REQUIRE(VulkanPlatformBase::LoadCache(tempRoot, TEXT("Overwrite.cache"), loaded));
        REQUIRE(loaded.Count() == second.Count());
        CHECK(memcmp(loaded.Get(), second.Get(), second.Count()) == 0);
    }
}

TEST_CASE("Vulkan pipeline cache blob validation")
{
    const auto header = MakeValidHeader();
    Array<byte> blob((int32)sizeof(VkPipelineCacheHeaderVersionOne));
    memcpy(blob.Get(), &header, sizeof(header));

    SECTION("Well-formed driver header is accepted")
    {
        // Regression: the previous check compared the first uint32 against nonexistent
        // "magic" constants, but the first field of VkPipelineCacheHeaderVersionOne is
        // headerSize (32), so every real driver blob was discarded as corrupt.
        CHECK(VulkanPlatformBase::ValidatePipelineCacheBlob(blob.Get(), blob.Count()));
    }

    SECTION("Empty blob is rejected")
    {
        CHECK(!VulkanPlatformBase::ValidatePipelineCacheBlob(nullptr, 0));
    }

    SECTION("Truncated blob is rejected")
    {
        CHECK(!VulkanPlatformBase::ValidatePipelineCacheBlob(blob.Get(), (uint32)(sizeof(VkPipelineCacheHeaderVersionOne) - 1)));
    }

    SECTION("Wrong headerSize is rejected")
    {
        Array<byte> bad = blob;
        const uint32 badSize = 20;
        memcpy(bad.Get(), &badSize, sizeof(uint32));
        CHECK(!VulkanPlatformBase::ValidatePipelineCacheBlob(bad.Get(), bad.Count()));
    }

    SECTION("Wrong headerVersion is rejected")
    {
        Array<byte> bad = blob;
        const uint32 badVersion = VK_PIPELINE_CACHE_HEADER_VERSION_ONE + 1;
        memcpy(bad.Get() + offsetof(VkPipelineCacheHeaderVersionOne, headerVersion), &badVersion, sizeof(uint32));
        CHECK(!VulkanPlatformBase::ValidatePipelineCacheBlob(bad.Get(), bad.Count()));
    }
}

#endif