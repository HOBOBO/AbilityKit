using System;
using System.Collections.Generic;
using System.Reflection;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 保存单个查看器的面板实例及其加载错误，面板不会在窗口间共享状态。
    /// </summary>
    internal sealed class BattleDebugPanelRegistry
    {
        private const int MaxLoadErrors = 8;
        private List<IBattleDebugPanel> _cache;
        private List<string> _loadErrors;

        internal IReadOnlyList<string> LoadErrors
        {
            get
            {
                if (_cache == null) Refresh();
                return _loadErrors;
            }
        }

        internal IReadOnlyList<IBattleDebugPanel> GetAll()
        {
            if (_cache == null) Refresh();
            return _cache;
        }

        internal void Refresh()
        {
            ClearSessionState();
            _cache = new List<IBattleDebugPanel>();
            _loadErrors = new List<string>();

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type[] types;
                try
                {
                    types = assemblies[i].GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }

                if (types == null) continue;

                for (int j = 0; j < types.Length; j++)
                {
                    var t = types[j];
                    if (t == null || t.IsAbstract) continue;
                    if (!typeof(IBattleDebugPanel).IsAssignableFrom(t)) continue;

                    try
                    {
                        var inst = (IBattleDebugPanel)Activator.CreateInstance(t);
                        if (inst != null) _cache.Add(inst);
                    }
                    catch (Exception ex)
                    {
                        if (_loadErrors.Count >= MaxLoadErrors) continue;
                        var root = ex is TargetInvocationException invocation && invocation.InnerException != null
                            ? invocation.InnerException
                            : ex;
                        _loadErrors.Add(t.FullName + ": " + root.GetType().Name + ": " + root.Message);
                    }
                }
            }

            _cache.Sort((a, b) => a.Order.CompareTo(b.Order));
        }

        internal void ClearSessionState()
        {
            if (_cache == null) return;
            for (var i = 0; i < _cache.Count; i++)
            {
                if (_cache[i] is IBattleDebugPanelSessionCleanup cleanup)
                    cleanup.ClearSessionState();
            }
        }
    }
}
