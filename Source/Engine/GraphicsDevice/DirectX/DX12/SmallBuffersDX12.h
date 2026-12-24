// Copyright (c) Wojciech Figat. All rights reserved.

#pragma once

#include "Engine/Core/Collections/Array.h"
#include "Engine/Platform/Platform.h"
#include "Engine/Platform/CriticalSection.h"
#include "ResourceOwnerDX12.h"

#if GRAPHICS_API_DIRECTX12

class GPUDeviceDX12;
class GPUContextDX12;
struct GPUBufferDescription;
namespace D3D12MA
{
    class VirtualBlock;
};

// Size of the shared buffer that small buffers are placed in
#define DX12_SMALL_BUFFERS_BLOCK_SIZE (2 * 1024 * 1024) // 2 MB

// Maximum size of the buffer to place in a shared buffer
#define DX12_SMALL_BUFFER_MAX_SIZE (32 * 1024) // 32 kB

/// <summary>
/// Places small vertex and index buffers inside larger buffers. In DirectX 12 every buffer needs at least 64 kB of a memory heap or its own memory allocation, which is slow to create and to release.
/// </summary>
class SmallBuffersDX12
{
public:
    /// <summary>
    /// Large buffer shared by small buffers. All of them have the same resource state.
    /// </summary>
    class Block : public ResourceOwnerDX12
    {
        friend SmallBuffersDX12;
    private:
        D3D12MA::VirtualBlock* _ranges = nullptr;
        uint64 _freeBytes = 0;

    public:
        // [ResourceOwnerDX12]
        GPUResource* AsGPUResource() const override
        {
            return nullptr;
        }
    };

    /// <summary>
    /// Range of the shared buffer.
    /// </summary>
    struct Allocation
    {
        SmallBuffersDX12::Block* Block = nullptr;
        uint64 Handle = 0;
        uint32 Offset = 0;
        uint32 Size = 0;
    };

private:
    struct FreeEntry
    {
        Allocation Range;
        uint64 TargetFrame;
    };

    struct UploadEntry
    {
        Allocation Range;
        int32 DataOffset;
        uint32 DataSize;
    };

    GPUDeviceDX12* _device;
    CriticalSection _locker;
    Array<Block*> _blocks;
    int32 _lastBlock = 0;
    Array<FreeEntry> _toFree;
    Array<UploadEntry> _uploads;
    Array<byte> _uploadsData;
    volatile int64 _hasUploads = 0;

public:
    SmallBuffersDX12(GPUDeviceDX12* device);

public:
    /// <summary>
    /// Checks if the buffer can be placed in a shared buffer.
    /// </summary>
    static bool CanUse(const GPUBufferDescription& desc);

    /// <summary>
    /// Allocates the range of the shared buffer. Can be used from any thread.
    /// </summary>
    /// <param name="size">The size (in bytes).</param>
    /// <param name="result">The result range.</param>
    /// <returns>True if failed, otherwise false.</returns>
    bool Allocate(uint32 size, Allocation& result);

    /// <summary>
    /// Frees the range once GPU no longer uses it. Can be used from any thread.
    /// </summary>
    void Free(const Allocation& range);

    /// <summary>
    /// Uploads the data to the range before the next drawing. Copies the data. Can be used from any thread.
    /// </summary>
    void Upload(const Allocation& range, const void* data, uint32 size);

    /// <summary>
    /// Runs the uploads added since the last call (if any). Called with the opened commands list on a rendering thread.
    /// </summary>
    FORCE_INLINE void FlushUploads(GPUContextDX12* context)
    {
        if (Platform::AtomicRead(&_hasUploads))
            RunUploads(context);
    }

    /// <summary>
    /// Runs the uploads and frees unused ranges. Called with the opened commands list, before any other rendering in a frame.
    /// </summary>
    void RenderBegin(GPUContextDX12* context);

    /// <summary>
    /// Releases all the memory. GPU has to be idle.
    /// </summary>
    void ReleaseGPU();

private:
    void RunUploads(GPUContextDX12* context);
    Block* CreateBlock();
};

#endif
