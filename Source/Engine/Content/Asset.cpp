// Copyright (c) Wojciech Figat. All rights reserved.

#include "Asset.h"
#include "Content.h"
#include "Deprecated.h"
#include "SoftAssetReference.h"
#include "Cache/AssetsCache.h"
#include "Loading/Tasks/LoadAssetTask.h"
#include "Engine/Core/Log.h"
#include "Engine/Core/LogContext.h"
#include "Engine/Graphics/GPUDevice.h"
#include "Engine/Physics/Physics.h"
#include "Engine/Profiler/ProfilerCPU.h"
#include "Engine/Profiler/ProfilerMemory.h"
#include "Engine/Scripting/ManagedCLR/MCore.h"
#include "Engine/Threading/MainThreadTask.h"
#include "Engine/Threading/ThreadLocal.h"

#if USE_EDITOR

#include "Engine/Engine/Globals.h"

ThreadLocal<bool> ContentDeprecatedFlags;

void ContentDeprecated::Mark()
{
    ContentDeprecatedFlags.Set(true);
}

bool ContentDeprecated::Clear(bool newValue)
{
    auto& flag = ContentDeprecatedFlags.Get();
    bool result = flag;
    flag = newValue;
    return result;
}

#endif

AssetReferenceBase::AssetReferenceBase(IAssetReference* owner)
    : _owner(owner)
{
}

AssetReferenceBase::~AssetReferenceBase()
{
    Asset* asset = _asset;
    if (asset)
    {
        _asset = nullptr;
        asset->RemoveReference(this);
    }
}

String AssetReferenceBase::ToString() const
{
    return _asset ? _asset->ToString() : TEXT("<null>");
}

void AssetReferenceBase::OnAssetChanged(Asset* asset, void* caller)
{
    if (_owner)
        _owner->OnAssetChanged(asset, this);
}

void AssetReferenceBase::OnAssetLoaded(Asset* asset, void* caller)
{
    if (_asset != asset)
        return;
    Loaded();
    if (_owner)
        _owner->OnAssetLoaded(asset, this);
}

void AssetReferenceBase::OnAssetUnloaded(Asset* asset, void* caller)
{
    if (_asset != asset)
        return;
    Unload();
    OnSet(nullptr);
    if (_owner)
        _owner->OnAssetUnloaded(asset, this);
}

void AssetReferenceBase::OnSet(Asset* asset)
{
    auto e = _asset;
    if (e != asset)
    {
        if (e)
            e->RemoveReference(this);
        _asset = e = asset;
        if (e)
            e->AddReference(this);
        Changed();
        if (_owner)
            _owner->OnAssetChanged(asset, this);
        if (e && e->IsLoaded())
        {
            Loaded();
            if (_owner)
                _owner->OnAssetLoaded(asset, this);
        }
    }
}

WeakAssetReferenceBase::~WeakAssetReferenceBase()
{
    Asset* asset = _asset;
    if (asset)
    {
        _asset = nullptr;
        asset->RemoveReference(this, true);
    }
}

String WeakAssetReferenceBase::ToString() const
{
    return _asset ? _asset->ToString() : TEXT("<null>");
}

void WeakAssetReferenceBase::OnAssetChanged(Asset* asset, void* caller)
{
}

void WeakAssetReferenceBase::OnAssetLoaded(Asset* asset, void* caller)
{
}

void WeakAssetReferenceBase::OnAssetUnloaded(Asset* asset, void* caller)
{
    if (_asset != asset)
        return;
    Unload();
    asset->RemoveReference(this, true);
    _asset = nullptr;
}

void WeakAssetReferenceBase::OnSet(Asset* asset)
{
    auto e = _asset;
    if (e != asset)
    {
        if (e)
            e->RemoveReference(this, true);
        _asset = e = asset;
        if (e)
            e->AddReference(this, true);
    }
}

SoftAssetReferenceBase::~SoftAssetReferenceBase()
{
    Asset* asset = _asset;
    if (asset)
    {
        _asset = nullptr;
        asset->RemoveReference(this);
    }
#if !BUILD_RELEASE
    _id = Guid::Empty;
#endif
}

String SoftAssetReferenceBase::ToString() const
{
    return _asset ? _asset->ToString() : (_id.IsValid() ? _id.ToString() : TEXT("<null>"));
}

void SoftAssetReferenceBase::OnAssetChanged(Asset* asset, void* caller)
{
}

void SoftAssetReferenceBase::OnAssetLoaded(Asset* asset, void* caller)
{
}

void SoftAssetReferenceBase::OnAssetUnloaded(Asset* asset, void* caller)
{
    if (_asset != asset)
        return;
    _asset->RemoveReference(this);
    _asset = nullptr;
    _id = Guid::Empty;
    Changed();
}

void SoftAssetReferenceBase::OnSet(Asset* asset)
{
    if (_asset == asset)
        return;
    if (_asset)
        _asset->RemoveReference(this);
    _asset = asset;
    _id = asset ? asset->GetID() : Guid::Empty;
    if (asset)
        asset->AddReference(this);
    Changed();
}

void SoftAssetReferenceBase::OnSet(const Guid& id)
{
    if (_id == id)
        return;
    if (_asset)
        _asset->RemoveReference(this);
    _asset = nullptr;
    _id = id;
    Changed();
}

void SoftAssetReferenceBase::OnResolve(const ScriptingTypeHandle& type)
{
    ASSERT(!_asset);
    _asset = ::LoadAsset(_id, type);
    if (_asset)
        _asset->AddReference(this);
}

Asset::Asset(const SpawnParams& params, const AssetInfo* info)
    : ManagedScriptingObject(params)
    , _refCount(0)
    , _loadState(0)
    , _loadingTask(0)
    , _reloadPending(0)
    , _deleteFileOnUnload(false)
    , _isVirtual(false)
{
}

int32 Asset::GetReferencesCount() const
{
    return (int32)Platform::AtomicRead(const_cast<int64 volatile*>(&_refCount));
}

void Asset::AddReference()
{
    Platform::InterlockedIncrement(&_refCount);
}

void Asset::AddReference(IAssetReference* ref, bool week)
{
    if (!week)
        Platform::InterlockedIncrement(&_refCount);
    if (ref)
    {
        //PROFILE_MEM(EngineDelegate); // Include references tracking memory within Delegate memory
        ScopeLock lock(_referencesLocker);
        _references.Add(ref);
    }
}

void Asset::RemoveReference()
{
    Platform::InterlockedDecrement(&_refCount);
}

void Asset::RemoveReference(IAssetReference* ref, bool week)
{
    if (ref)
    {
        ScopeLock lock(_referencesLocker);
        _references.Remove(ref);
    }
    if (!week)
        Platform::InterlockedDecrement(&_refCount);
}

String Asset::ToString() const
{
    return String::Format(TEXT("{0}, {1}, {2}"), GetTypeName(), GetID(), GetPath());
}

void Asset::OnDeleteObject()
{
    PROFILE_CPU_NAMED("Asset.Unload");
    ASSERT(IsInMainThread());

    // Send event to the gameplay so it can release handle to this asset
    // This may happen when asset gets removed but sth is still referencing it (eg. in managed code)
    if (!IsInternalType())
        Content::AssetDisposing(this);

    const bool wasMarkedToDelete = _deleteFileOnUnload != 0;
#if USE_EDITOR
    const String path = wasMarkedToDelete ? String(GetPath()) : String::Empty;
    const bool isVirtual = IsVirtual(); // Read before the base call below deletes this object
#endif
    const Guid id = GetID();

    // Fire unload event (every object referencing this asset or it's data should release reference so later actions are safe)
    onUnload_MainThread();

    // Remove from pool
    Content::onAssetUnload(this);

    // Unload asset data (in a safe way to protect asset data)
    Locker.Lock();
    if (IsLoaded())
    {
        unload(false);
        Platform::AtomicStore(&_loadState, (int64)LoadState::Unloaded);
    }
    Locker.Unlock();

#if BUILD_DEBUG
    // Ensure no object is referencing it (except managed instance if exists)
    //ASSERT(_refCount == (HasManagedInstance() ? 1 : 0));
#endif

    // Base (after it `this` is invalid)
    ManagedScriptingObject::OnDeleteObject();

#if USE_EDITOR
    if (wasMarkedToDelete)
    {
        LOG(Info, "Deleting asset '{0}':{1}.", path, id.ToString());

        // Remove from registry
        Content::GetRegistry()->DeleteAsset(id, nullptr);

        // Delete file
        if (!isVirtual)
            Content::deleteFileSafety(path, &id);
    }
#endif
}

bool Asset::CreateManaged()
{
    // Base
    if (ManagedScriptingObject::CreateManaged())
        return true;

    // Managed objects holds a reference to this asset until it will be removed by GC
    AddReference();

    return false;
}

void Asset::DestroyManaged()
{
    // Clear reference
    if (HasManagedInstance())
    {
        RemoveReference();
    }

    // Base
    ManagedScriptingObject::DestroyManaged();
}

void Asset::OnManagedInstanceDeleted()
{
    // Clear reference
    RemoveReference();

    // Cleanup
    if (_gcHandle)
    {
        MCore::GCHandle::Free(_gcHandle);
        _gcHandle = 0;
    }

    // But do not delete itself
}

void Asset::OnScriptingDispose()
{
    // Delete C# object
    if (IsRegistered())
        UnregisterObject();
    DestroyManaged();

    // Don't delete C++ object
}

void Asset::ChangeID(const Guid& newId)
{
    // Only virtual asset can change ID
    if (!IsVirtual())
        CRASH;

    // ID has to be unique
    if (Content::GetAsset(newId) != nullptr)
        CRASH;

    const Guid oldId = _id;
    ManagedScriptingObject::ChangeID(newId);
    Content::onAssetChangeId(this, oldId, newId);
}

#if USE_EDITOR

bool Asset::ShouldDeleteFileOnUnload() const
{
    return _deleteFileOnUnload != 0;
}

#endif

uint64 Asset::GetMemoryUsage() const
{
    uint64 result = sizeof(Asset);
    Locker.Lock();
    if (Platform::AtomicRead(&_loadingTask))
        result += sizeof(ContentLoadTask);
    result += (Loaded.Capacity() + Reloading.Capacity() + Unloaded.Capacity()) * sizeof(Delegate<Asset*>::FunctionType);
PRAGMA_DISABLE_DEPRECATION_WARNINGS;
    result += (OnLoaded.Capacity() + OnReloading.Capacity() + OnUnloaded.Capacity()) * sizeof(EventType::FunctionType);
PRAGMA_ENABLE_DEPRECATION_WARNINGS;
    result += _references.Capacity() * sizeof(HashSet<IAssetReference*>::Bucket);
    Locker.Unlock();
    return result;
}

void Asset::Reload()
{
    // Virtual assets are memory-only so reloading them makes no sense
    if (IsVirtual())
        return;
    PROFILE_CPU_NAMED("Asset.Reload");

    // It's better to call it from the main thread
    if (IsInMainThread())
    {
        // If the asset is still loading, reload it once that load ends instead of waiting for it here.
        // Waiting can stall: the load may be running on this very thread (eg. a nested asset load re-saved a dependency
        // and notified this asset in the middle of its own load) or on a thread that needs the main thread to progress.
        Platform::AtomicStore(&_reloadPending, 1);
        if (Platform::AtomicRead(&_loadingTask) != 0)
            return;
        if (Platform::InterlockedCompareExchange(&_reloadPending, 0, 1) != 1)
            return; // The load that just ended took the pending reload and will schedule it

        LOG(Info, "Reloading asset {0}", ToString());

        // Flush the pending loaded event (if any)
        WaitForLoaded();

        // Fire event
        if (!IsInternalType())
            Content::AssetReloading(this);
PRAGMA_DISABLE_DEPRECATION_WARNINGS;
        OnReloading(this);
        Reloading(this);
PRAGMA_ENABLE_DEPRECATION_WARNINGS;

        ScopeLock lock(Locker);

        // Cancel any still-running loading task (e.g. if WaitForLoaded timed out)
        Platform::AtomicStore(&_loadingTask, 0);

        if (IsLoaded() || LastLoadFailed())
        {
            // Unload current data
            unload(true);
            Platform::AtomicStore(&_loadState, (int64)LoadState::Unloaded);
        }

        // Start reloading process
        startLoading();
    }
    else
    {
        Function<void()> action;
        action.Bind<Asset, &Asset::Reload>(this);
        Task::StartNew(New<MainThreadActionTask>(action, this));
    }
}

bool Asset::WaitForLoaded(double timeoutInMilliseconds) const
{
    // This function is used many time when some parts of the engine need to wait for asset loading end (it may fail but has to end).
    // But it cannot be just a simple active-wait loop.
    // Imagine following situation:
    // Content Pool has 2 loading threads.
    // Both start to load layered materials which need to be recompiled (Material Generator work).
    // Every of these materials is made of a few layers.
    // To load child layer Material Generator is requesting Content Pool to load it fully.
    // However this cannot be done because Pool has limited threads and all of them may requesting more loads to be done.
    //
    // To solve that problem we have different solutions:
    // 1) add more loading threads (bad idea)
    // 2) content loading could use thread pool to enqueue single tasks (still risky due to many tasks queued and limited Thread Pool size (need to build graph of dependencies?))
    // 3) content loading could detect asset load calls from content loader threads and load requested asset without stalls
    // 4) every asset could expose dependencies and content system could load required dependencies earlier
    //
    // 3) and 4) are good solutions. 4) would require more work but will be needed in future for building system to gather assets for game packages.
    // But WaitForLoaded could detect if is called from the Loading Thead and manually load dependent asset. It's fairly easy to do and will work out.

    // Early out if asset has been already loaded
    if (IsLoaded())
    {
        // If running on a main thread we can flush asset `Loaded` event
        if (IsInMainThread())
        {
            Content::tryCallOnLoaded((Asset*)this);
        }

        return false;
    }

    // Check if loading failed
    Platform::MemoryBarrier();
    if (LastLoadFailed())
        return true;

    // Check if has missing loading task
    Platform::MemoryBarrier();
    const auto loadingTask = (ContentLoadTask*)Platform::AtomicRead(&_loadingTask);
    if (loadingTask == nullptr)
    {
        if (IsLoaded())
            return false;
        LOG(Warning, "WaitForLoaded asset \'{0}\' failed. No loading task attached and asset is not loaded.", ToString());
        return true;
    }

    PROFILE_CPU();
    ZoneColor(TracyWaitZoneColor);
    const StringView path(GetPath());
    ZoneText(*path, path.Length());

    Content::WaitForTask(loadingTask, timeoutInMilliseconds);

    // If running on a main thread we can flush asset `Loaded` event
    if (IsInMainThread() && IsLoaded())
    {
        Content::tryCallOnLoaded((Asset*)this);
    }

    return !IsLoaded();
}

void Asset::InitAsVirtual()
{
    // Be a virtual thing
    _isVirtual = true;

    // Be a loaded thing
    Platform::AtomicStore(&_loadState, (int64)LoadState::Loaded);
}

void Asset::CancelStreaming()
{
    // Cancel loading task but go over asset locker to prevent case if other load threads still loads asset while it's reimported on other thread
    Locker.Lock();
    auto loadingTask = (ContentLoadTask*)Platform::AtomicRead(&_loadingTask);
    Locker.Unlock();
    if (loadingTask)
    {
        Platform::AtomicStore(&_loadingTask, 0);
        LOG(Warning, "Cancel loading task for \'{0}\'", ToString());
        loadingTask->Cancel();
        onLoadingTaskEnded();
    }
}

#if USE_EDITOR

void Asset::GetReferences(Array<Guid>& assets, Array<String>& files) const
{
    // Fallback to the old API
PRAGMA_DISABLE_DEPRECATION_WARNINGS;
    GetReferences(assets);
PRAGMA_ENABLE_DEPRECATION_WARNINGS;
}

void Asset::GetReferences(Array<Guid>& output) const
{
    // No refs by default
}

Array<Guid> Asset::GetReferences() const
{
    Array<Guid> result;
    Array<String> files;
    GetReferences(result, files);
    return result;
}

bool Asset::Save(const StringView& path)
{
    LOG(Warning, "Asset type '{}' does not support saving.", GetTypeName());
    return true;
}

#endif

void Asset::DeleteManaged()
{
    if (HasManagedInstance())
    {
        if (IsRegistered())
            UnregisterObject();
        DestroyManaged();
    }
}

ContentLoadTask* Asset::createLoadingTask()
{
    // Spawn new task and cache pointer
    return New<LoadAssetTask>(this);
}

void Asset::startLoading()
{
    PROFILE_MEM(ContentAssets);
    ASSERT(!IsLoaded());
    auto task = (Task*)Platform::AtomicRead(&_loadingTask);
    ASSERT(task == nullptr || task->IsFinished() || task->IsCanceled());
    auto loadingTask = createLoadingTask();
    ASSERT(loadingTask != nullptr);
    Platform::AtomicStore(&_loadingTask, (intptr)loadingTask);
    loadingTask->Start();
}

void Asset::releaseStorage()
{
}

bool Asset::IsInternalType() const
{
    return false;
}

bool Asset::onLoad(LoadAssetTask* task)
{
    // It may fail when task is cancelled and new one was created later (don't crash but just end with an error)
    if (task->Asset.Get() != this || Platform::AtomicRead(&_loadingTask) == 0)
        return true;
    LogContextScope logContext(GetID());

    Locker.Lock();

    // Re-check after acquiring lock (loading task may have been cleared by Reload, or replaced by a new task)
    if (Platform::AtomicRead(&_loadingTask) == 0)
    {
        Locker.Unlock();
        return true;
    }

    // Load asset
    LoadResult result;
#if USE_EDITOR
    auto& deprecatedFlag = ContentDeprecatedFlags.Get();
    bool prevDeprecated = deprecatedFlag;
    deprecatedFlag = false;
#endif
    {
        PROFILE_CPU_ASSET(this);
        result = loadAsset();
    }
    const bool isLoaded = result == LoadResult::Ok;
    const bool failed = !isLoaded;
#if USE_EDITOR
    const bool isDeprecated = deprecatedFlag;
    deprecatedFlag = prevDeprecated;
#endif
    Platform::AtomicStore(&_loadState, (int64)(isLoaded ? LoadState::Loaded : LoadState::LoadFailed));
    if (failed)
    {
        LOG(Error, "Loading asset \'{0}\' result: {1}.", ToString(), ToString(result));
    }

    // Unlink task
    Platform::AtomicStore(&_loadingTask, 0);
    ASSERT(failed || IsLoaded() == isLoaded);

    Locker.Unlock();

    // Run the reload that was requested during this load
    onLoadingTaskEnded();

    // Send event
    if (isLoaded)
    {
        // Register event `OnLoaded` invoke on main thread
        // We don't want to fire it here because current thread is content loader.
        // This allows to reduce mutexes and locks (max one frame delay isn't hurting but provides more safety)
        Content::onAssetLoaded(this);
    }
    
#if USE_EDITOR
    // Auto-save deprecated assets to get rid of data in an old format
    if (isDeprecated && isLoaded && !IsVirtual() && !GetPath().StartsWith(StringUtils::GetDirectoryName(Globals::TemporaryFolder)))
    {
        PROFILE_CPU_NAMED("Asset.Save");
        LOG(Info, "Resaving asset '{}' that uses deprecated data format", ToString());
        if (Save())
        {
            LOG(Error, "Failed to resave asset '{}'", ToString());
        }
    }
#endif

    return failed;
}

PRAGMA_DISABLE_DEPRECATION_WARNINGS;

void Asset::onLoadingTaskEnded()
{
    if (Platform::InterlockedCompareExchange(&_reloadPending, 0, 1) == 1)
    {
        // Always go through the main thread queue (never reload inline, this can be called from within the asset's own load)
        Function<void()> action;
        action.Bind<Asset, &Asset::Reload>(this);
        Task::StartNew(New<MainThreadActionTask>(action, this));
    }
}

void Asset::onLoaded()
{
    if (IsInMainThread())
    {
        onLoaded_MainThread();
    }
    else if (OnLoaded.IsBinded() || Loaded.IsBinded() || _references.HasItems())
    {
        // Delay event call to the main thread
        Function<void()> action;
        action.Bind<Asset, &Asset::onLoaded>(this);
        Task::StartNew(New<MainThreadActionTask>(action, this));
    }
}

void Asset::onLoaded_MainThread()
{
    ASSERT(IsInMainThread());

    // Send event
    ScopeLock lock(_referencesLocker);
    for (const auto& e : _references)
        e.Item->OnAssetLoaded(this, this);
    OnLoaded(this);
    Loaded(this);
}

void Asset::onUnload_MainThread()
{
    // Note: asset should not be locked now (Locker should be free) so other thread won't be locked.
    ASSERT(IsInMainThread());

    // Cancel any streaming before calling OnUnloaded event
    CancelStreaming();

    // Send event
    ScopeLock lock(_referencesLocker);
    for (const auto& e : _references)
        e.Item->OnAssetUnloaded(this, this);
    OnUnloaded(this);
    Unloaded(this);
}

PRAGMA_ENABLE_DEPRECATION_WARNINGS;

bool Asset::WaitForInitGraphics()
{
#define IS_GPU_NOT_READY() (GPUDevice::Instance == nullptr || GPUDevice::Instance->GetState() != GPUDevice::DeviceState::Ready)
    if (!IsInMainThread() && IS_GPU_NOT_READY())
    {
        PROFILE_CPU();
        ZoneColor(TracyWaitZoneColor);
        int32 timeout = 1000;
        while (IS_GPU_NOT_READY() && timeout-- > 0)
            Platform::Sleep(1);
        if (IS_GPU_NOT_READY())
            return true;
    }
#undef IS_GPU_NOT_READY
    return false;
}

bool Asset::WaitForInitPhysics()
{
    if (!IsInMainThread() && !Physics::DefaultScene)
    {
        PROFILE_CPU();
        ZoneColor(TracyWaitZoneColor);
        int32 timeout = 1000;
        while (!Physics::DefaultScene && timeout-- > 0)
            Platform::Sleep(1);
        if (!Physics::DefaultScene)
            return true;
    }
    return false;
}

#if USE_EDITOR

bool Asset::OnCheckSave(const StringView& path) const
{
    if (LastLoadFailed())
    {
        LOG(Warning, "Saving asset that failed to load.");
        if (path.IsEmpty())
            return false;
    }
    if (WaitForLoaded())
    {
        LOG(Error, "Asset loading failed. Cannot save it.");
        return true;
    }
    if (IsVirtual() && path.IsEmpty())
    {
        LOG(Error, "To save virtual asset asset you need to specify the target asset path location.");
        return true;
    }
    return false;
}

#endif
