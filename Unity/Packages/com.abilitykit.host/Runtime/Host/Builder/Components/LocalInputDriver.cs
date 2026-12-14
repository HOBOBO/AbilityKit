using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.Host.Transport;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 在宿主步进前按世界冲刷本地队列，不验证客户端、不推进帧时钟，也不直接执行世界输入。
    /// 每个世界保持入队顺序，世界间不承诺分发顺序；附加、提交、订阅与分发须串行访问。
    /// </summary>
    public sealed class LocalInputDriver : IInputDriver
    {
        private HostRuntime _runtime;
        private HostRuntimeOptions _options;
        private readonly Dictionary<WorldId, List<PlayerInputCommand>> _pendingInputs = new Dictionary<WorldId, List<PlayerInputCommand>>();
        private readonly List<Action<WorldId, FrameIndex, PlayerInputCommand[]>> _handlers = new List<Action<WorldId, FrameIndex, PlayerInputCommand[]>>();
        private readonly Action<float> _onPreTick;

        /// <summary>
        /// 构造未附加的驱动器，暂不绑定宿主前置回调。
        /// </summary>
        public LocalInputDriver()
        {
            _onPreTick = OnPreTick;
        }

        /// <summary>
        /// 保存非空宿主及配置，在其前置 Hook 登记输入分发；重复附加不会自动移除旧回调。
        /// </summary>
        public void Attach(HostRuntime runtime, HostRuntimeOptions options)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
            _options = options ?? throw new ArgumentNullException(nameof(options));

            _options.PreTick.Add(_onPreTick);
        }

        /// <summary>
        /// 从当前配置移除一项前置回调，清空待处理输入与订阅；不释放宿主。
        /// </summary>
        public void Detach()
        {
            if (_options != null)
            {
                _options.PreTick.Remove(_onPreTick);
            }

            _pendingInputs.Clear();
            _handlers.Clear();
            _runtime = null;
            _options = null;
        }

        /// <summary>
        /// 附加后按世界标识缓存命令；不校验连接或世界是否存在，也不执行输入。
        /// 返回真只表示本地入队，命令内部引用不会深复制。
        /// </summary>
        public bool SubmitInput(ServerClientId clientId, WorldId worldId, PlayerInputCommand input)
        {
            if (_runtime == null) return false;

            if (!_pendingInputs.TryGetValue(worldId, out var list))
            {
                list = new List<PlayerInputCommand>();
                _pendingInputs[worldId] = list;
            }

            list.Add(input);
            return true;
        }

        /// <summary>
        /// 按登记顺序添加回调，忽略空值并允许重复。
        /// 每个世界的一批输入共用一份数组且帧号固定为零；回调不得修改共享数组或重入改变分发集合。
        /// </summary>
        public void AddInputsFlushed(Action<WorldId, FrameIndex, PlayerInputCommand[]> handler)
        {
            if (handler != null)
            {
                _handlers.Add(handler);
            }
        }

        /// <summary>
        /// 移除首个相等的非空回调；不得在分发期间调用。
        /// </summary>
        public void RemoveInputsFlushed(Action<WorldId, FrameIndex, PlayerInputCommand[]> handler)
        {
            if (handler != null)
            {
                _handlers.Remove(handler);
            }
        }

        private void OnPreTick(float deltaTime)
        {
            if (_runtime == null) return;

            foreach (var kv in _pendingInputs)
            {
                var worldId = kv.Key;
                var inputs = kv.Value;

                if (inputs.Count == 0) continue;

                var frame = new FrameIndex(0);
                var inputArray = inputs.ToArray();
                /*
                 * 先清空该世界的队列再发通知；回调失败不会重试或回填这一批输入。
                 */
                inputs.Clear();

                foreach (var handler in _handlers)
                {
                    handler?.Invoke(worldId, frame, inputArray);
                }
            }
        }
    }
}
