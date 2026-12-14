using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host.Framework
{
    /// <summary>
    /// 保存模块装卸次序；不追踪单个模块是否安装、也不自动回滚部分失败。
    /// </summary>
    public sealed class HostRuntimeModuleHost
    {
        private readonly List<IHostRuntimeModule> _modules = new List<IHostRuntimeModule>(8);

        /// <summary>
        /// 将非空模块追加到列表并返回当前集合；不去重，也不立即安装。
        /// </summary>
        public HostRuntimeModuleHost Add(IHostRuntimeModule module)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));
            _modules.Add(module);
            return this;
        }

        /// <summary>
        /// 按追加顺序在调用线程安装所有模块；异常立即传播，之前成功的安装保持生效。
        /// 调用方不得在装卸期间修改列表，也不应依赖重复安装的幂等性。
        /// </summary>
        public void InstallAll(HostRuntime runtime, HostRuntimeOptions options)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (options == null) throw new ArgumentNullException(nameof(options));
            for (int i = 0; i < _modules.Count; i++)
            {
                _modules[i]?.Install(runtime, options);
            }
        }

        /// <summary>
        /// 按与追加相反的顺序尝试卸载；异常立即中断，列表不清空，也不检查模块是否曾安装。
        /// </summary>
        public void UninstallAll(HostRuntime runtime, HostRuntimeOptions options)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            if (options == null) throw new ArgumentNullException(nameof(options));
            for (int i = _modules.Count - 1; i >= 0; i--)
            {
                _modules[i]?.Uninstall(runtime, options);
            }
        }
    }
}
