// Copyright (c) Wojciech Figat. All rights reserved.

#include "DefaultGPUTasksExecutor.h"
#include "GPUTasksContext.h"
#include "GPUTask.h"
#include "GPUTasksManager.h"
#include "Tasks/GPUUploadBufferTask.h"
#include "Engine/Graphics/GPUDevice.h"
#include "Engine/Graphics/GPUPass.h"
#include "Engine/Profiler/ProfilerCPU.h"
#include "Engine/Profiler/ProfilerGPU.h"

// Maximum amount of tasks to run per frame (excluding buffer uploads that fit into the budget below)
#define GPU_TASKS_PER_FRAME 32
// Maximum amount of data (in bytes) to upload to buffers per frame before counting buffer uploads as regular tasks (buffers are often small, eg. platforms that upload initial data of every buffer with a task)
#define GPU_TASKS_BUFFER_UPLOAD_PER_FRAME (8 * 1024 * 1024)

DefaultGPUTasksExecutor::DefaultGPUTasksExecutor()
    : _context(nullptr)
{
}

String DefaultGPUTasksExecutor::ToString() const
{
    return TEXT("Default GPU Async Executor");
}

void DefaultGPUTasksExecutor::FrameBegin()
{
    PROFILE_CPU();

    // Ensure to have valid async context
    if (_context == nullptr)
        _context = createContext();

    _context->OnFrameBegin();

    // Default implementation performs async operations on start of the frame which is synchronized with a rendering thread
    GPUTask* buffer[GPU_TASKS_PER_FRAME];
    auto tasksManager = GPUDevice::Instance->GetTasksManager();
    int32 count = tasksManager->RequestWork(buffer, GPU_TASKS_PER_FRAME);
    if (count == 0)
        return;
    PROFILE_GPU("GPUTasks");
    GPUMemoryPass pass(_context->GPU);
    int32 tasksLeft = GPU_TASKS_PER_FRAME;
    int64 bufferUploadLeft = GPU_TASKS_BUFFER_UPLOAD_PER_FRAME;
    while (count > 0)
    {
        for (int32 i = 0; i < count; i++)
        {
            GPUTask* task = buffer[i];
            if (task->GetType() == GPUTask::Type::UploadBuffer && bufferUploadLeft > 0)
                bufferUploadLeft -= ((GPUUploadBufferTask*)task)->GetDataSize();
            else
                tasksLeft--;
            _context->Run(task);
        }
        count = tasksLeft > 0 ? tasksManager->RequestWork(buffer, tasksLeft) : 0;
    }
}

void DefaultGPUTasksExecutor::FrameEnd()
{
    PROFILE_CPU();
    ASSERT(_context != nullptr);
    _context->OnFrameEnd();
}
