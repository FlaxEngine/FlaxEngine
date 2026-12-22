// Copyright (c) Wojciech Figat. All rights reserved.

#include "GPUTasksManager.h"
#include "GPUTask.h"
#include "GPUTasksExecutor.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/Types/String.h"
#include "Engine/Graphics/GPUDevice.h"

bool GPUTask::Execute(GPUTasksContext* context)
{
    // The task can be canceled from another thread after RequestWork picked it as queued (eg. a texture upload canceled by streaming or content unload), so take it atomically
    if (Platform::InterlockedCompareExchange((int64 volatile*)&_state, (int64)TaskState::Running, (int64)TaskState::Queued) != (int64)TaskState::Queued)
        return true;
    ASSERT(_context == nullptr);
    if (IsCancelRequested())
    {
        // Cancel was requested before the task started: skip it (the canceling thread ends it)
        SetState(TaskState::Canceled);
        return true;
    }

    // Perform an operation
    const auto result = run(context);

    // Process result
    if (IsCancelRequested())
    {
        SetState(TaskState::Canceled);
    }
    else if (result != Result::Ok)
    {
        LOG(Warning, "\'{0}\' failed with result: {1}", ToString(), ToString(result));
        OnFail();
    }
    else
    {
        // Save task completion point (for synchronization)
        // Context goes first: another thread canceling the task reads it once IsSyncing() (which checks _syncPoint) is true
        _context = context;
        Platform::MemoryBarrier();
        _syncPoint = context->GetCurrentSyncPoint();
        if (_syncLatency == 0)
        {
            // No delay on sync
            Sync();
        }
    }
    return false;
}

String GPUTask::ToString() const
{
    return String::Format(TEXT("GPU Async Task {0} ({1})"), ToString(GetType()), (int32)GetState());
}

void GPUTask::Enqueue()
{
    Platform::AtomicStore(&_listed, 1);
    GPUDevice::Instance->GetTasksManager()->_tasks.Add(this);
}

void GPUTask::OnDeleteObject()
{
    // While the tasks manager lists the task it reads the task, so the manager deletes it when it drops it (see GPUTasksManager::Unlist)
    if (Platform::InterlockedCompareExchange(&_listed, 2, 1) == 1)
        return;
    Task::OnDeleteObject();
}

void GPUTask::OnCancel()
{
    // Check if task is waiting for sync (very likely situation)
    if (IsSyncing())
    {
        // Task has been performed but is waiting for a CPU/GPU sync so we have to cancel that
        GPUTasksContext* context = _context;
        if (context)
            context->OnCancelSync(this);
        _context = nullptr;
        SetState(TaskState::Canceled);
    }

    // Base
    Task::OnCancel();
}

GPUTasksManager::GPUTasksManager()
{
    _buffers[0].EnsureCapacity(64);
    _buffers[1].EnsureCapacity(64);
}

void GPUTasksManager::SetExecutor(GPUTasksExecutor* value)
{
    if (value != _executor && value)
    {
        if (_executor)
        {
            SAFE_DELETE(_executor);
        }

        _executor = value;
    }
}

void GPUTasksManager::Dispose()
{
    // Cancel all performed tasks (that are waiting for sync)
    SAFE_DELETE(_executor);

    // Cleanup (the tasks are no longer listed: a task whose deletion came due is deleted, the others are canceled)
    for (GPUTask* task : _buffers[0])
        Unlist(task);
    for (GPUTask* task : _buffers[1])
        Unlist(task);
    Task::CancelAll(_buffers[0]);
    Task::CancelAll(_buffers[1]);
    _bufferIndex = 0;
    GPUTask* tasks[16];
    std::size_t count;
    while ((count = _tasks.try_dequeue_bulk(tasks, ARRAY_COUNT(tasks))) != 0)
    {
        for (std::size_t i = 0; i != count; i++)
        {
            Unlist(tasks[i]);
            tasks[i]->Cancel();
        }
    }
}

void GPUTasksManager::Unlist(GPUTask* task)
{
    // A task whose deletion came due while listed is deleted now that nothing lists it
    if (Platform::InterlockedExchange(&task->_listed, 0) == 2)
        task->DeleteObject();
}

void GPUTasksManager::FrameBegin()
{
    _executor->FrameBegin();
}

void GPUTasksManager::FrameEnd()
{
    _executor->FrameEnd();
}

int32 GPUTasksManager::RequestWork(GPUTask** buffer, int32 maxCount)
{
    const auto b1Index = _bufferIndex;
    const auto b2Index = (_bufferIndex + 1) % 2;
    auto& b1 = _buffers[b1Index];
    auto& b2 = _buffers[b2Index];

    // Take maximum amount of tasks to the buffer at once
    ASSERT(b1.IsEmpty());
    const int32 takenTasksCount = (int32)_tasks.try_dequeue_bulk(b1.Get(), maxCount);
    b2.Add(b1.Get(), takenTasksCount);

    int32 count = 0;

    // Filter taken tasks to keep maxTotalComplexity limit
    b1.Clear();
    int32 i = 0;
    for (; i < b2.Count() && count < maxCount; i++)
    {
        auto task = b2[i];
        const auto state = task->GetState();
        switch (state)
        {
        case TaskState::Failed:
        case TaskState::Canceled:
        case TaskState::Finished:
            // Skip task
            Unlist(task);
            break;
        case TaskState::Queued:
            // Run queued task
            Unlist(task);
            buffer[count++] = task;
            break;
        case TaskState::Created:
        case TaskState::Running:
        default:
            // Keep task for the next RequestWork
            b1.Add(task);
            break;
        }
    }
    const int32 itemsLeft = b2.Count() - i;
    if (itemsLeft > 0)
        b1.Add(&b2[i], itemsLeft);
    b2.Clear();

    // Swap buffers
    _bufferIndex = b2Index;

    return count;
}

String GPUTasksManager::ToString() const
{
    return TEXT("GPU Tasks Manager");
}
