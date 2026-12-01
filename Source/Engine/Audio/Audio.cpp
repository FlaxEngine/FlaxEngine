// Copyright (c) Wojciech Figat. All rights reserved.

#include "Audio.h"
#include "AudioBackend.h"
#include "AudioSettings.h"
#include "Engine/Scripting/ScriptingType.h"
#include "Engine/Scripting/BinaryModule.h"
#include "Engine/Level/Level.h"
#include "Engine/Profiler/ProfilerCPU.h"
#include "Engine/Profiler/ProfilerMemory.h"
#include "Engine/Engine/Engine.h"
#include "Engine/Engine/CommandLine.h"
#include "Engine/Core/Log.h"
#include "Engine/Engine/EngineService.h"
#if AUDIO_API_NONE
#include "None/AudioBackendNone.h"
#endif
#if AUDIO_API_PS4
#include "Platforms/PS4/Engine/Audio/AudioBackendPS4.h"
#endif
#if AUDIO_API_PS5
#include "Platforms/PS5/Engine/Audio/AudioBackendPS5.h"
#endif
#if AUDIO_API_SWITCH
#include "Platforms/Switch/Engine/Audio/AudioBackendSwitch.h"
#endif
#if AUDIO_API_OPENAL
#include "OpenAL/AudioBackendOAL.h"
#endif
#if AUDIO_API_XAUDIO2
#include "XAudio2/AudioBackendXAudio2.h"
#endif

float AudioDataInfo::GetLength() const
{
    return (float)NumSamples / (float)Math::Max(1U, SampleRate * NumChannels);
}

Array<AudioListener*> Audio::Listeners;
Array<AudioSource*> Audio::Sources;
Array<AudioDevice> Audio::Devices;
Action Audio::DevicesChanged;
Action Audio::ActiveDeviceChanged;
Action Audio::DeviceAdded;
Action Audio::DeviceRemoved;
Delegate<AudioDataInfo, Span<byte>> Audio::InputRead;
AudioBackend* AudioBackend::Instance = nullptr;

namespace
{
    float MasterVolume = 1.0f;
    float Volume = 1.0f;
    int32 ActiveDeviceIndex = -1;
    bool MuteOnFocusLoss = true;
    bool EnableHRTF = true;
    bool InputOpen = false;
    StringAnsi ExplicitDeviceName;
    StringAnsi SystemDefaultDeviceName;
    BytesContainer InputBuffer;
}

class AudioService : public EngineService
{
public:

    AudioService()
        : EngineService(TEXT("Audio"), -22)
    {
    }

    bool Init() override;
    void Update() override;
    void Dispose() override;
};

AudioService AudioServiceInstance;

namespace
{
    void OnEnginePause()
    {
        AudioBackend::SetVolume(0.0f);
    }

    void OnEngineUnpause()
    {
        AudioBackend::SetVolume(Volume);
    }
}

void AudioSettings::Apply()
{
    ::MuteOnFocusLoss = MuteOnFocusLoss;
    if (AudioBackend::Instance != nullptr)
    {
        Audio::SetDopplerFactor(DopplerFactor);
        Audio::SetEnableHRTF(EnableHRTF);
    }
}

AudioDevice* Audio::GetActiveDevice()
{
    if (ActiveDeviceIndex >= 0 && ActiveDeviceIndex < Devices.Count())
        return &Devices[ActiveDeviceIndex];

    if (!SystemDefaultDeviceName.IsEmpty() && Devices.HasItems())
    {
        for (int32 i = 0; i < Devices.Count(); i++)
        {
            if (Devices[i].InternalName == SystemDefaultDeviceName)
                return &Devices[i];
        }
    }

    if (Devices.HasItems())
        return &Devices[0];

    return nullptr;
}

int32 Audio::GetActiveDeviceIndex()
{
    return ActiveDeviceIndex;
}

int32 Audio::GetActiveDeviceResolvedIndex()
{
    AudioDevice* active = GetActiveDevice();
    if (active != nullptr)
    {
        for (int32 i = 0; i < Devices.Count(); i++)
        {
            if (&Devices[i] == active)
                return i;
        }
    }
    return -1;
}

void Audio::SetActiveDeviceIndex(int32 index)
{
    index = Math::Clamp(index, -1, Devices.Count() - 1);
    if (index >= 0 && index < Devices.Count())
        ExplicitDeviceName = Devices[index].InternalName;
    else
        ExplicitDeviceName.Clear();

    if (ActiveDeviceIndex == index)
        return;

    ActiveDeviceIndex = index;

    AudioBackend::OnActiveDeviceChanged();

    ActiveDeviceChanged();
}

void Audio::SetActiveDeviceIndexSilent(int32 index)
{
    ActiveDeviceIndex = Math::Clamp(index, -1, Devices.Count() - 1);
}

const StringAnsi& Audio::GetExplicitDeviceName()
{
    return ExplicitDeviceName;
}

void Audio::SetSystemDefaultDeviceName(const StringAnsi& name)
{
    SystemDefaultDeviceName = name;
}

float Audio::GetMasterVolume()
{
    return MasterVolume;
}

void Audio::SetMasterVolume(float value)
{
    MasterVolume = Math::Saturate(value);
}

float Audio::GetVolume()
{
    return Volume;
}

void Audio::SetDopplerFactor(float value)
{
    value = Math::Max(0.0f, value);
    AudioBackend::SetDopplerFactor(value);
}

bool Audio::GetEnableHRTF()
{
    return EnableHRTF;
}

void Audio::SetEnableHRTF(bool value)
{
    if (EnableHRTF == value)
        return;
    if (value && EnumHasNoneFlags(AudioBackend::Features(), AudioBackend::FeatureFlags::HRTF))
    {
        LOG(Warning, "HRTF audio is not supported.");
        return;
    }
    EnableHRTF = value;
    AudioBackend::Listener::ReinitializeAll();
}

bool Audio::OpenInput()
{
    if (InputOpen)
        return false;
    InputOpen = !AudioBackend::Input::Open();
    return !InputOpen;
}

void Audio::CloseInput()
{
    if (!InputOpen)
        return;
    InputOpen = false;
    InputBuffer.Release();
    AudioBackend::Input::Close();
}

bool AudioService::Init()
{
    PROFILE_CPU_NAMED("Audio.Init");
    PROFILE_MEM(Audio);
    const auto settings = AudioSettings::Get();
    const bool mute = CommandLine::Options.Mute.IsTrue() || settings->DisableAudio;

    // Pick a backend to use
    AudioBackend* backend = nullptr;
#if AUDIO_API_NONE
    if (mute)
        backend = New<AudioBackendNone>();
#endif
#if AUDIO_API_PS4
    if (!backend)
        backend = New<AudioBackendPS4>();
#endif
#if AUDIO_API_PS5
    if (!backend)
        backend = New<AudioBackendPS5>();
#endif
#if AUDIO_API_SWITCH
    if (!backend)
        backend = New<AudioBackendSwitch>();
#endif
#if AUDIO_API_OPENAL
    if (!backend)
        backend = New<AudioBackendOAL>();
#endif
#if AUDIO_API_XAUDIO2
	if (!backend)
		backend = New<AudioBackendXAudio2>();
#endif
#if AUDIO_API_NONE
    if (!backend)
        backend = New<AudioBackendNone>();
#else
    if (mute)
        LOG(Warning, "Cannot use mute audio. Null Audio Backend not available on this platform.");
#endif
    if (backend == nullptr)
    {
        LOG(Error, "Failed to create audio backend.");
        return true;
    }
    AudioBackend::Instance = backend;

    LOG(Info, "Audio system initialization... (backend: {0})", AudioBackend::Name());

    EnableHRTF = settings->EnableHRTF;
    if (AudioBackend::Init())
    {
        LOG(Warning, "Failed to initialize audio backend.");
    }
    if (EnableHRTF && EnumHasNoneFlags(AudioBackend::Features(), AudioBackend::FeatureFlags::HRTF))
    {
        LOG(Warning, "HRTF audio is not supported.");
        EnableHRTF = false;
    }

    Engine::Pause.Bind(&OnEnginePause);
    Engine::Unpause.Bind(&OnEngineUnpause);

    return false;
}

void AudioService::Update()
{
    PROFILE_CPU_NAMED("Audio.Update");
    PROFILE_MEM(Audio);

    // Update the master volume
    float masterVolume = MasterVolume;
    if (MuteOnFocusLoss && Engine::IsPlayMode() && !Engine::HasFocus)
    {
        // Mute audio if app has no user focus
        masterVolume = 0.0f;
    }
    if (Math::NotNearEqual(Volume, masterVolume))
    {
        Volume = masterVolume;
        AudioBackend::SetVolume(masterVolume);
    }

    AudioBackend::Update();

    // Read input samples
    if (InputOpen)
    {
        PROFILE_CPU_NAMED("Input");
        AudioDataInfo format;
        if (!AudioBackend::Input::Read(format) && format.NumSamples)
        {
            constexpr float maxReadSizeInSeconds = 1.0f;
            format.NumSamples = Math::Min(format.NumSamples, (uint32)(maxReadSizeInSeconds * format.SampleRate));
            const uint32 bufferCapacity = format.NumSamples * format.BitDepth / 8;
            InputBuffer.Allocate(bufferCapacity);
            if (!AudioBackend::Input::Read(format, InputBuffer.Get()))
            {
                Audio::InputRead(format, InputBuffer);
            }
        }
    }
}

void AudioService::Dispose()
{
    ASSERT(Audio::Sources.IsEmpty() && Audio::Listeners.IsEmpty());

    // Cleanup
    Audio::Devices.Resize(0);
    if (AudioBackend::Instance)
    {
        AudioBackend::Dispose();
        Delete(AudioBackend::Instance);
        AudioBackend::Instance = nullptr;
    }
    ActiveDeviceIndex = -1;
}
