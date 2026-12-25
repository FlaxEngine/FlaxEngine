// Copyright (c) Wojciech Figat. All rights reserved.

#if GRAPHICS_API_DIRECTX12

#include "SmallBuffersDX12.h"
#include "GPUDeviceDX12.h"
#include "GPUContextDX12.h"
#include "../RenderToolsDX.h"
#include "Engine/Engine/Engine.h"
#include "Engine/Graphics/GPUBufferDescription.h"
#include "Engine/Profiler/ProfilerCPU.h"
#include "Engine/Profiler/ProfilerMemory.h"
#include "Engine/Threading/Threading.h"
#include <ThirdParty/D3D12MemoryAllocator/D3D12MemAlloc.h>

SmallBuffersDX12::SmallBuffersDX12(GPUDeviceDX12* device)
    : _device(device)
{
}

bool SmallBuffersDX12::CanUse(const GPUBufferDescription& desc)
{
    // Only buffers that are read by the input assembler: these don't need any views and can stay in a single state for the whole frame drawing
    return desc.Usage == GPUResourceUsage::Default &&
            desc.Size > 0 && desc.Size <= DX12_SMALL_BUFFER_MAX_SIZE &&
            (desc.Flags & ~(GPUBufferFlags::VertexBuffer | GPUBufferFlags::IndexBuffer)) == GPUBufferFlags::None &&
            desc.Flags != GPUBufferFlags::None;
}

bool SmallBuffersDX12::Allocate(uint32 size, Allocation& result)
{
    D3D12MA::VIRTUAL_ALLOCATION_DESC desc = {};
    desc.Size = size;
    desc.Alignment = 16;
    D3D12MA::VirtualAllocation allocation = {};
    UINT64 offset = 0;
    ScopeLock lock(_locker);

    // Try to use existing blocks (start with the last one used)
    Block* block = nullptr;
    for (int32 i = 0; i < _blocks.Count(); i++)
    {
        const int32 index = (_lastBlock + i) % _blocks.Count();
        Block* e = _blocks[index];
        if (e->_freeBytes >= size && SUCCEEDED(e->_ranges->Allocate(&desc, &allocation, &offset)))
        {
            block = e;
            _lastBlock = index;
            break;
        }
    }

    // Add a new block
    if (!block)
    {
        block = CreateBlock();
        if (!block)
            return true;
        _lastBlock = _blocks.Count();
        _blocks.Add(block);
        if (FAILED(block->_ranges->Allocate(&desc, &allocation, &offset)))
            return true;
    }

    block->_freeBytes -= size;
    result.Block = block;
    result.Handle = allocation.AllocHandle;
    result.Offset = (uint32)offset;
    result.Size = size;
    return false;
}

void SmallBuffersDX12::Free(const Allocation& range)
{
    ScopeLock lock(_locker);
    _toFree.Add({ range, Engine::FrameCount + DX12_RESOURCE_DELETE_SAFE_FRAMES_COUNT });
}

void SmallBuffersDX12::Upload(const Allocation& range, const void* data, uint32 size)
{
    ASSERT(size <= range.Size);
    ScopeLock lock(_locker);
    _uploads.Add({ range, _uploadsData.Count(), size });
    _uploadsData.Add((const byte*)data, (int32)size);
    Platform::AtomicStore(&_hasUploads, 1);
}

void SmallBuffersDX12::RunUploads(GPUContextDX12* context)
{
    PROFILE_CPU_NAMED("Upload Small Buffers");
    ScopeLock lock(_locker);
    for (const UploadEntry& e : _uploads)
        context->SetResourceState(e.Range.Block, D3D12_RESOURCE_STATE_COPY_DEST);
    context->FlushResourceBarriers();
    for (const UploadEntry& e : _uploads)
        _device->UploadBuffer.UploadBuffer(context->GetCommandList(), e.Range.Block->GetResource(), e.Range.Offset, _uploadsData.Get() + e.DataOffset, e.DataSize);
    _uploads.Clear();
    if (_uploadsData.Capacity() > DX12_SMALL_BUFFERS_BLOCK_SIZE)
        _uploadsData.SetCapacity(0, false); // Don't keep the memory after a large upload (eg. level loading)
    else
        _uploadsData.Clear();
    Platform::AtomicStore(&_hasUploads, 0);
}

void SmallBuffersDX12::RenderBegin(GPUContextDX12* context)
{
    // Upload the data (before freeing ranges, so data never goes to a range that is already used by the other buffer)
    FlushUploads(context);

    ScopeLock lock(_locker);

    // Free the ranges that are no longer used by GPU
    if (_toFree.HasItems())
    {
        const uint64 currentFrame = Engine::FrameCount;
        int32 left = 0;
        for (int32 i = 0; i < _toFree.Count(); i++)
        {
            const FreeEntry e = _toFree[i];
            if (e.TargetFrame > currentFrame)
            {
                _toFree[left++] = e;
                continue;
            }
            D3D12MA::VirtualAllocation allocation;
            allocation.AllocHandle = e.Range.Handle;
            e.Range.Block->_ranges->FreeAllocation(allocation);
            e.Range.Block->_freeBytes += e.Range.Size;
        }
        const bool anyFreed = left != _toFree.Count();
        _toFree.Resize(left);

        // Release empty blocks (keep a single one to be reused)
        bool hasEmpty = false;
        for (int32 i = _blocks.Count() - 1; anyFreed && i >= 0; i--)
        {
            Block* block = _blocks[i];
            if (!block->_ranges->IsEmpty())
                continue;
            if (!hasEmpty)
            {
                hasEmpty = true;
                continue;
            }
            _blocks.RemoveAt(i);
            block->_ranges->Release();
            block->releaseResource();
            Delete(block);
        }
    }
}

void SmallBuffersDX12::ReleaseGPU()
{
    ScopeLock lock(_locker);
    _uploads.Resize(0);
    _uploadsData.Resize(0);
    _toFree.Resize(0);
    for (Block* block : _blocks)
    {
        block->_ranges->Clear();
        block->_ranges->Release();
        block->_allocation->Release();
        block->_resource->Release();
        Delete(block);
    }
    _blocks.Resize(0);
}

SmallBuffersDX12::Block* SmallBuffersDX12::CreateBlock()
{
    PROFILE_CPU();
    PROFILE_MEM(GraphicsBuffers);

    // Create buffer
    D3D12_RESOURCE_DESC resourceDesc;
    resourceDesc.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER;
    resourceDesc.Alignment = 0;
    resourceDesc.Width = DX12_SMALL_BUFFERS_BLOCK_SIZE;
    resourceDesc.Height = 1;
    resourceDesc.DepthOrArraySize = 1;
    resourceDesc.MipLevels = 1;
    resourceDesc.Format = DXGI_FORMAT_UNKNOWN;
    resourceDesc.SampleDesc.Count = 1;
    resourceDesc.SampleDesc.Quality = 0;
    resourceDesc.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    resourceDesc.Flags = D3D12_RESOURCE_FLAG_DENY_SHADER_RESOURCE;
    D3D12MA::ALLOCATION_DESC allocationDesc = {};
    allocationDesc.HeapType = D3D12_HEAP_TYPE_DEFAULT;
    allocationDesc.Flags = D3D12MA::ALLOCATION_FLAG_COMMITTED;
    ID3D12Resource* resource;
    D3D12MA::Allocation* allocation;
    HRESULT result = _device->Allocator->CreateResource(&allocationDesc, &resourceDesc, D3D12_RESOURCE_STATE_COMMON, nullptr, &allocation, IID_PPV_ARGS(&resource));
    LOG_DIRECTX_RESULT_WITH_RETURN(result, nullptr);

    // Create ranges allocator
    D3D12MA::VIRTUAL_BLOCK_DESC blockDesc = {};
    blockDesc.Size = DX12_SMALL_BUFFERS_BLOCK_SIZE;
    D3D12MA::VirtualBlock* ranges;
    result = D3D12MA::CreateVirtualBlock(&blockDesc, &ranges);
    if (FAILED(result))
    {
        allocation->Release();
        resource->Release();
        LOG_DIRECTX_RESULT(result);
        return nullptr;
    }

    auto block = New<Block>();
    block->_allocation = allocation;
    block->_ranges = ranges;
    block->_freeBytes = DX12_SMALL_BUFFERS_BLOCK_SIZE;
    block->initResource(resource, D3D12_RESOURCE_STATE_COMMON, 1);
    DX_SET_DEBUG_NAME(resource, TEXT("Small Buffers"));
    return block;
}

#endif
