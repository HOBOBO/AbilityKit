#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using AbilityKit.Ability.World;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 按 Entitas 世界实例管理热修复的准备、切换与释放。
    /// </summary>
    /// <remarks>
    /// 进程级门禁拒绝并发和重入转换，但不阻止世界 Tick。宿主应在世界线程的安全点调用。
    /// </remarks>
    public static class HotReloadRuntime
    {
        /// <summary>
        /// 保存世界主系统表的代理槽位及当前已提交的热修复；二者的释放时机不同。
        /// </summary>
        private sealed class WorldState
        {
            public HotfixSystemProxy? Proxy;
            public HotfixServiceOverlay? Overlay;
            public IHotfixEntry? CurrentEntry;
            public global::Entitas.Systems? CurrentFeature;
        }

        private static int _transitionActive;
        private static readonly ConditionalWeakTable<IEntitasWorld, WorldState> States =
            new ConditionalWeakTable<IEntitasWorld, WorldState>();

        /// <summary>
        /// 初始化候选并拆除旧系统后切换代理；失败时不提交候选。
        /// </summary>
        /// <remarks>
        /// 候选容器准备失败时，返回阶段错误，不安装候选或拆除已提交系统。
        /// 不回滚已发生的静态重置、业务副作用或旧系统清理。失败诊断不能据此证明旧系统仍可继续执行。
        /// </remarks>
        public static bool Apply(IEntitasWorld? world, IHotfixEntry? entry, out string? error)
        {
            error = null;
            if (world == null)
            {
                error = "world is null";
                return false;
            }
            if (entry == null)
            {
                error = "entry is null";
                return false;
            }

            if (!TryEnterTransition(out error))
                return false;

            try
            {
                var state = States.GetValue(world, _ => new WorldState());
                return ApplyWithinTransition(world, state, entry, out error);
            }
            finally
            {
                Volatile.Write(ref _transitionActive, 0);
            }
        }

        private static bool ApplyWithinTransition(IEntitasWorld world, WorldState state, IHotfixEntry entry, out string? error)
        {
            error = null;

            try
            {
                HotReloadStaticRegistry.ResetAll();
            }
            catch (Exception e)
            {
                error = FormatError("static reset", e);
                return false;
            }

            try
            {
                EnsureProxy(world, state);
            }
            catch (Exception e)
            {
                error = FormatError("proxy setup", e);
                return false;
            }

            HotfixServiceOverlay overlay;
            global::Entitas.Systems feature;
            try
            {
                overlay = new HotfixServiceOverlay(world.Services);
                feature = new global::Entitas.Systems();
            }
            catch (Exception errorDuringSetup)
            {
                error = FormatError("candidate setup", errorDuringSetup);
                return false;
            }

            try
            {
                entry.Install(world.Contexts, feature, overlay);
            }
            catch (Exception e)
            {
                error = DiscardCandidate("install", e, overlay, feature);
                return false;
            }

            try
            {
                feature.Initialize();
            }
            catch (Exception e)
            {
                error = DiscardCandidate("initialize", e, overlay, feature);
                return false;
            }

            if (state.CurrentEntry != null)
            {
                try
                {
                    state.CurrentEntry.Uninstall(world.Contexts, world.Systems, state.Overlay!);
                }
                catch (Exception e)
                {
                    error = DiscardCandidate("uninstall previous entry", e, overlay, feature);
                    return false;
                }
            }

            if (state.CurrentFeature != null)
            {
                try
                {
                    state.CurrentFeature.TearDown();
                }
                catch (Exception e)
                {
                    error = DiscardCandidate("tear down previous feature", e, overlay, feature);
                    return false;
                }
            }

            state.Overlay?.Clear();
            state.Proxy!.SetCurrent(feature);
            state.Overlay = overlay;
            state.CurrentEntry = entry;
            state.CurrentFeature = feature;
            return true;
        }

        /// <summary>
        /// 断开指定世界的代理并释放热修复状态；未登记的世界无需清理。
        /// </summary>
        /// <remarks>
        /// 已进入清理后，即使卸载或拆除报错也会清除已提交的入口、系统和服务覆盖。
        /// 已挂入主系统表的空代理保留原槽位，供同一存活世界重新应用时复用。
        /// </remarks>
        public static bool ReleaseWorld(IEntitasWorld? world, out string? error)
        {
            error = null;
            if (world == null)
            {
                error = "world is null";
                return false;
            }

            if (!TryEnterTransition(out error))
                return false;

            try
            {
                if (!States.TryGetValue(world, out var state) || state == null)
                    return true;

                List<Exception>? errors = null;
                state.Proxy?.SetCurrent(null);

                if (state.CurrentEntry != null)
                {
                    try
                    {
                        state.CurrentEntry.Uninstall(world.Contexts, world.Systems, state.Overlay!);
                    }
                    catch (Exception e)
                    {
                        AddError(ref errors, e);
                    }
                }

                if (state.CurrentFeature != null)
                {
                    try
                    {
                        state.CurrentFeature.TearDown();
                    }
                    catch (Exception e)
                    {
                        AddError(ref errors, e);
                    }
                }

                state.Overlay?.Clear();
                state.CurrentEntry = null;
                state.CurrentFeature = null;
                state.Overlay = null;
                if (state.Proxy == null)
                    States.Remove(world);

                if (errors == null)
                    return true;

                error = FormatError("release world", new AggregateException(errors));
                return false;
            }
            finally
            {
                Volatile.Write(ref _transitionActive, 0);
            }
        }

        private static void EnsureProxy(IEntitasWorld world, WorldState state)
        {
            if (state.Proxy != null)
                return;

            var proxy = new HotfixSystemProxy(() =>
            {
                if (!ReleaseWorld(world, out var releaseError))
                    throw new InvalidOperationException(releaseError);
            });
            world.Systems.Add(proxy);
            state.Proxy = proxy;
        }

        private static bool TryEnterTransition(out string? error)
        {
            if (Interlocked.CompareExchange(ref _transitionActive, 1, 0) == 0)
            {
                error = null;
                return true;
            }

            error = "A concurrent or reentrant hot reload transition is already active.";
            return false;
        }

        private static string DiscardCandidate(
            string stage,
            Exception primaryError,
            HotfixServiceOverlay candidateOverlay,
            global::Entitas.Systems candidateFeature)
        {
            candidateOverlay.Clear();
            try
            {
                candidateFeature.TearDown();
            }
            catch (Exception cleanupError)
            {
                return FormatError(stage, new AggregateException(primaryError, cleanupError));
            }

            return FormatError(stage, primaryError);
        }

        private static void AddError(ref List<Exception>? errors, Exception error)
        {
            if (errors == null)
                errors = new List<Exception>();
            errors.Add(error);
        }

        private static string FormatError(string stage, Exception error)
        {
            return $"Hot reload {stage} failed: {error}";
        }
    }
}
