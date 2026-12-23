// Copyright (c) Wojciech Figat. All rights reserved.

#pragma once

#include "Engine/Core/NonCopyable.h"
#include "Engine/Core/Collections/Array.h"
#include "Engine/Core/Types/String.h"
#include "Engine/Scripting/ScriptingType.h"
#include "RenderStats.h"

#if COMPILE_WITH_PROFILER

// Profiler events buffers capacity (tweaked manually)
#define PROFILER_GPU_EVENTS_FRAMES 6

/// <summary>
/// Provides GPU performance measuring methods.
/// </summary>
API_CLASS(Static) class FLAXENGINE_API ProfilerGPU
{
    DECLARE_SCRIPTING_TYPE_NO_SPAWN(ProfilerGPU);
    friend class Engine;
    friend class GPUDevice;
public:
    /// <summary>
    /// Represents single GPU profiling event data.
    /// </summary>
    API_STRUCT(NoDefault) struct Event
    {
        DECLARE_SCRIPTING_TYPE_MINIMAL(Event);

        /// <summary>
        /// The owned event name, retained while GPU queries and captured frames are consumed.
        /// </summary>
        API_FIELD() String Name;

        /// <summary>
        /// The timer query used to get the exact event time on a GPU. Assigned and managed by the internal profiler layer.
        /// </summary>
        API_FIELD() uint64 Query;

        /// <summary>
        /// The rendering stats for this event. When event is active it holds the stats on event begin.
        /// </summary>
        API_FIELD() RenderStatsData Stats;

        /// <summary>
        /// The event execution time on a GPU (in milliseconds).
        /// </summary>
        API_FIELD() float Time;

        /// <summary>
        /// The event depth. Value 0 is used for the root events.
        /// </summary>
        API_FIELD() int32 Depth;

        /// <summary>
        /// True if event timer query is active.
        /// </summary>
        API_FIELD() bool QueryActive;
    };

    /// <summary>
    /// Implements simple profiling events buffer that holds single frame data.
    /// </summary>
    class EventBuffer : public NonCopyable
    {
    private:
        bool _isResolved = true;
        Array<Event> _data;

    public:
        /// <summary>
        /// The index of the frame buffer was used for recording events (for the last time).
        /// </summary>
        uint64 FrameIndex;

        /// <summary>
        /// Sum of all present events duration on CPU during this frame (in milliseconds).
        /// </summary>
        float PresentTime;

        /// <summary>
        /// Determines whether this buffer has ready data (resolved and not empty).
        /// </summary>
        bool HasData() const;

        /// <summary>
        /// Ends all used timer queries.
        /// </summary>
        void EndAllQueries();

        /// <summary>
        /// Tries the resolve this frame. Skips if already resolved or has no collected events.
        /// </summary>
        void TryResolve();

        /// <summary>
        /// Gets the event at the specified index.
        /// </summary>
        /// <param name="index">The index.</param>
        /// <returns>The event</returns>
        Event* Get(const int32 index)
        {
            return &_data[index];
        }

        /// <summary>
        /// Adds new event to the buffer.
        /// </summary>
        /// <param name="e">The initial event data.</param>
        /// <returns>The event index.</returns>
        int32 Add(const Event& e);

        /// <summary>
        /// Extracts the buffer data.
        /// </summary>
        /// <param name="data">The output data.</param>
        void Extract(Array<Event>& data) const;

        /// <summary>
        /// Clears this buffer.
        /// </summary>
        void Clear();
    };

public:
    /// <summary>
    /// True if GPU profiling is enabled, otherwise false to disable events collecting and GPU timer queries usage. Can be changed during rendering.
    /// </summary>
    API_FIELD(Attributes="DebugCommand") static bool Enabled;

    /// <summary>
    /// True if GPU events are enabled (see GPUContext::EventBegin), otherwise false. Cannot be changed during rendering.
    /// </summary>
    API_FIELD(Attributes="DebugCommand") static bool EventsEnabled;

    /// <summary>
    /// The current frame buffer to collect events.
    /// </summary>
    static int32 CurrentBuffer;

    /// <summary>
    /// The event buffers (one per frame).
    /// </summary>
    static EventBuffer Buffers[PROFILER_GPU_EVENTS_FRAMES];

public:
    // Callbacks used by the profiler to notify about GPU events. These can be used to integrate with external profilers like NVIDIA Nsight PerfSDK.
    typedef void (*EventBeginDelegate)(const Char* name, int32 depth, int32 index, class GPUContext* context);
    typedef void (*EventEndDelegate)(int32 index, class GPUContext* context);
    static EventBeginDelegate EventBegin;
    static EventEndDelegate EventEnd;

    // Callbacks used by the profiler to notify about GPU frame begin (before commands recording) and end (after submit/present). These can be used to integrate with external profilers like NVIDIA Nsight PerfSDK.
    typedef void (*FrameDelegate)();
    static FrameDelegate FrameBegin;
    static FrameDelegate FrameEnd;

public:
    /// <summary>
    /// Begins the event. Call EndEvent with index parameter equal to the returned value by BeginEvent function.
    /// </summary>
    /// <param name="name">The event name.</param>
    /// <param name="force">True if force begin event, even if profiling is didabled.</param>
    /// <returns>The event token index</returns>
    static int32 BeginEvent(const Char* name, bool force = false);

    /// <summary>
    /// Ends the active event.
    /// </summary>
    /// <param name="index">The event token index returned by the BeginEvent method.</param>
    static void EndEvent(int32 index);

    /// <summary>
    /// Tries to get the rendering stats from the last frame drawing (that has been resolved and has valid data).
    /// </summary>
    /// <param name="drawTimeMs">The draw execution time on a GPU (in milliseconds).</param>
    /// <param name="presentTimeMs">The final frame present time on a CPU (in milliseconds). Time game waited for vsync or GPU to finish previous frame rendering.</param>
    /// <param name="statsData">The rendering stats data.</param>
    /// <returns>True if got the data, otherwise false.</returns>
    API_FUNCTION() static bool GetLastFrameData(float& drawTimeMs, float& presentTimeMs, RenderStatsData& statsData);

    /// <summary>Gets CPU present wait for the latest draw without waiting for GPU query results.</summary>
    static float GetLastPresentTime() { return LastPresentTime; }

    /// <summary>
    /// Profiles next frame(s) rendering performance and dumps the results to the log (as a hierarchy structure). When using more than 1 frame, the results are averaged for more accurate profiling (especially for A/B testing).
    /// </summary>
    /// <param name="frames">Amount of frames to profile for more stable results (event durations are averaged). Value 0 uses default of 4 frames.</param>
    API_FUNCTION(Attributes="DebugCommand") static void Dump(int32 frames = 4);

private:
    static void BeginFrame();
    static void OnPresent();
    static void OnPresentTime(float time);

    /// <summary>CPU present wait from the latest completed draw, independent of delayed GPU query resolution.</summary>
    static float LastPresentTime;
    static void EndFrame();
    static void Dispose();
};

/// <summary>
/// Helper structure used to call BeginEvent/EndEvent within single code block.
/// </summary>
struct ScopeProfileBlockGPU
{
    int32 Index;

    FORCE_INLINE ScopeProfileBlockGPU(const Char* name)
    {
        Index = ProfilerGPU::BeginEvent(name);
    }

    FORCE_INLINE ~ScopeProfileBlockGPU()
    {
        ProfilerGPU::EndEvent(Index);
    }
};

// Shortcut macro for profiling rendering on GPU
#define PROFILE_GPU(name) ScopeProfileBlockGPU ProfileBlockGPU(TEXT(name))

#else

// Empty macros for disabled profiler
#define PROFILE_GPU(name)

#endif
