// Copyright (c) Wojciech Figat. All rights reserved.

#include "Timer.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Engine/EngineService.h"
#include "Engine/Engine/Time.h"
#include "Engine/Profiler/ProfilerCPU.h"

struct TimerData
{
    uint32 Handle;
    float LoopInterval;
    float TimeLeft;
    bool Active;
    Function<void()> Callback;
};

class TimerService : public EngineService
{
public:
    TimerService()
        : EngineService(TEXT("Timer"))
    {
    }

    void Update() override;
};

namespace
{
    CriticalSection Locker;
    uint32 HandleCounter = 1;
    Array<TimerData> Timers;
    TimerService TimerServiceInstance;
}

Timer Timer::Create(const Function<void()>& callback, float delay, float loopInterval)
{
    TimerData timer;
    timer.LoopInterval = loopInterval;
    timer.TimeLeft = delay;
    timer.Active = true;
    timer.Callback = callback;

    Locker.Lock();
    timer.Handle = HandleCounter++;
    Timers.Add(timer);
    Locker.Unlock();

    return { timer.Handle };
}

void Timer::Pause(Timer timer, bool unpause)
{
    if (timer.Handle == 0)
        return;
    Locker.Lock();
    for (auto& e : Timers)
    {
        if (e.Handle == timer.Handle)
        {
            e.Active = unpause;
            break;
        }
    }
    Locker.Unlock();
}

void Timer::Destroy(Timer timer)
{
    if (timer.Handle == 0)
        return;
    Locker.Lock();
    for (int32 i = 0; i < Timers.Count(); i++)
    {
        if (Timers[i].Handle == timer.Handle)
        {
            Timers.RemoveAt(i);
            break;
        }
    }
    Locker.Unlock();
}

void TimerService::Update()
{
    PROFILE_CPU();
    float deltaTime = Time::GetUnscaledDeltaTime();
    Locker.Lock();
    for (int32 i = Timers.Count() - 1; i >= 0; i--)
    {
        auto& timer = Timers[i];
        if (!timer.Active)
            continue;
        timer.TimeLeft -= deltaTime;
        if (timer.TimeLeft <= 0)
        {
            timer.Callback();
            if (timer.LoopInterval >= 0)
            {
                timer.TimeLeft = timer.LoopInterval;
            }
            else
            {
                Timers.RemoveAt(i);
            }
        }
    }
    Locker.Unlock();
}
