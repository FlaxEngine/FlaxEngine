// Copyright (c) Wojciech Figat. All rights reserved.

#include "GPUSwapChain.h"
#include "GPUContext.h"
#include "GPUDevice.h"
#include "Textures/GPUTexture.h"
#include "Async/GPUSyncPoint.h"
#include "Engine/Core/Log.h"
#include "Engine/Engine/Engine.h"
#include "Engine/Threading/Task.h"

class GPUSwapChainDownloadTask : public Task
{
    friend GPUSwapChain;

public:
    GPUSwapChain* SwapChain;
    GPUTexture* Texture;
    uint64 CopyFrame = 0;

    ~GPUSwapChainDownloadTask()
    {
        if (Texture)
            Texture->DeleteObject(5);
    }

    String ToString() const override
    {
        return TEXT("GPUSwapChainDownloadTask");
    }

    bool Run() override
    {
        return false;
    }

    void Enqueue() override
    {
    }
};

GPUSwapChain::GPUSwapChain()
{
#if GPU_ENABLE_RESOURCE_NAMING
    SetName(TEXT("Swap Chain (backbuffers)"));
#endif
}

bool GPUSwapChain::IsHDR() const
{
    return false;
}

void GPUSwapChain::SetHDR(bool hdr)
{
#if PLATFORM_HAS_HDR
    Resize(GetWidth(), GetHeight(), hdr);
#endif
}

void GPUSwapChain::CopyBackbuffer(GPUContext* context, GPUTexture* dst)
{
    context->Draw(dst, GetBackBufferView());
}

Task* GPUSwapChain::DownloadDataAsync(TextureData& result)
{
    if (_downloadTask)
    {
        LOG(Warning, "Can download window backuffer data only once at the time.");
        return nullptr;
    }

    auto texture = GPUDevice::Instance->CreateTexture();
    if (texture->Init(GPUTextureDescription::New2D(GetWidth(), GetHeight(), GetFormat(), GPUTextureFlags::None, 1).ToStagingReadback()))
    {
        LOG(Warning, "Failed to create staging texture for the window swapchain backuffer download.");
        return nullptr;
    }

    auto task = New<GPUSwapChainDownloadTask>();
    task->SwapChain = this;
    task->Texture = texture;

    const auto downloadTask = texture->DownloadDataAsync(result);
    task->ContinueWith(downloadTask);

    _downloadTask = task;
    return task;
}

void GPUSwapChain::End(RenderTask* task)
{
    if (_downloadTask)
    {
        auto downloadTask = (GPUSwapChainDownloadTask*)_downloadTask;
        if (downloadTask->CopyFrame == 0)
        {
            auto context = GPUDevice::Instance->GetMainContext();
            CopyBackbuffer(context, downloadTask->Texture);
            downloadTask->CopyFrame = Engine::FrameCount;
        }
        else if (Engine::FrameCount >= downloadTask->CopyFrame + GPU_ASYNC_LATENCY)
        {
            // Read the staging texture after the GPU has done the copy
            downloadTask->Execute();
            _downloadTask = nullptr;
        }
    }
}

void GPUSwapChain::Present(bool vsync)
{
    // Check if need to show the window after the 1st paint
    if (_window->_showAfterFirstPaint)
    {
        _window->_showAfterFirstPaint = false;
        _window->Show();
    }

    // Count amount of present calls
    _presentCount++;
}

String GPUSwapChain::ToString() const
{
#if GPU_ENABLE_RESOURCE_NAMING
    return String::Format(TEXT("SwapChain {0}x{1}, {2}"), GetWidth(), GetHeight(), GetName());
#else
	return TEXT("SwapChain");
#endif
}

GPUResourceType GPUSwapChain::GetResourceType() const
{
    return GPUResourceType::Texture;
}
