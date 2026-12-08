// Copyright (c) Wojciech Figat. All rights reserved.

#pragma once

#include "Engine/Core/Delegate.h"

/// <summary>
/// Gameplay timer that schedules action to be performed after a delay or at regular intervals.
/// Timers are used to execute code after a specified time has elapsed, allowing for delayed or repeated execution of functions.
/// </summary>
API_STRUCT(NoDefault, MarshalAs=uint32) struct FLAXENGINE_API Timer
{
    DECLARE_SCRIPTING_TYPE_MINIMAL(Timer);

public:
    /// <summary>
    /// Handle of the timer. Value 0 is invalid.
    /// </summary>
    API_FIELD() uint32 Handle;

public:
    /// <summary>
    /// Creates a new timer that will execute the specified callback after a delay or at regular intervals.
    /// </summary>
    /// <param name="callback">The callback to execute.</param>
    /// <param name="delay">The delay before the first execution (in seconds).</param>
    /// <param name="loopInterval">The interval between looped executions (in seconds). Negative value means no looping. Zero value means looping with no interval (on every tick).</param>
    /// <returns>The created timer.</returns>
    API_FUNCTION() static Timer Create(const Function<void()>& callback, float delay, float loopInterval = -1);

    /// <summary>
    /// Pauses or unpauses the timer. When paused, the timer will not execute its callback until it is unpaused.
    /// </summary>
    /// <param name="timer">The timer to pause or unpause.</param>
    /// <param name="unpause">Whether to unpause the timer.</param>
    API_FUNCTION() static void Pause(Timer timer, bool unpause = false);

    /// <summary>
    /// Destroys the timer, stopping it from executing its callback. After calling this function, the timer is no longer valid and should not be used.
    /// </summary>
    /// <param name="timer">The timer to destroy.</param>
    API_FUNCTION() static void Destroy(Timer timer);

public:
    Timer() { Handle = 0; }
    Timer(const Timer& other) { Handle = other.Handle; }
    Timer(Timer&& other) noexcept { Handle = other.Handle; }
    Timer(uint32 handle) { Handle = handle; }
    Timer& operator=(const Timer& other) { Handle = other.Handle; return *this; }
    Timer& operator=(Timer&& other) noexcept { Handle = other.Handle; return *this; }
    Timer& operator=(uint32 handle) noexcept { Handle = handle; return *this; }
    operator uint32() const { return Handle; }
    operator bool() const { return Handle != 0; }
};

template<>
struct TIsPODType<Timer>
{
    enum { Value = true };
};

inline uint32 GetHash(const Timer& key)
{
    return key.Handle;
}
