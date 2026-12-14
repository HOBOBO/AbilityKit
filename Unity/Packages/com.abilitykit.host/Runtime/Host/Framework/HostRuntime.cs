using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host.Transport;
using AbilityKit.Core.Logging;
using AbilityKit.Ability.World.Abstractions;
using AbilityKit.Ability.World.Management;

namespace AbilityKit.Ability.Host.Framework
{
    /// <summary>
    /// 把世界管理器、宿主回调和服务端连接组合成可主动驱动的宿主，不自行调度时间或选择同步模式。
    /// 连接表由内部锁保护；世界、功能注册及回调应遵循各自的串行访问约束。
    /// </summary>
    public sealed class HostRuntime : IWorldHost, IServerConnectionHost
    {
        private readonly IWorldManager _worlds;
        private readonly HostRuntimeOptions _options;
        private readonly object _clientsSync = new object();

        private readonly HostRuntimeFeatures _features = new HostRuntimeFeatures();

        private readonly Dictionary<ServerClientId, IServerConnection> _clients = new Dictionary<ServerClientId, IServerConnection>();

        /// <summary>
        /// 使用指定世界管理器构造不带生命周期或消息回调的宿主。
        /// </summary>
        public HostRuntime(IWorldManager worlds)
            : this(worlds, null)
        {
        }

        /// <summary>
        /// 保存非空世界管理器和可选配置的原引用，不创建世界或安装模块。
        /// </summary>
        public HostRuntime(IWorldManager worlds, HostRuntimeOptions options)
        {
            _worlds = worlds ?? throw new ArgumentNullException(nameof(worlds));
            _options = options;
        }

        /// <summary>
        /// 返回原世界管理器；直接调用它将绕过宿主的生命周期回调和消息广播。
        /// </summary>
        public IWorldManager Worlds => _worlds;

        /// <summary>
        /// 返回此宿主的可变功能注册表，不接管已登记功能的资源释放。
        /// </summary>
        public IHostRuntimeFeatures Features => _features;

        /// <summary>
        /// 按客户端标识在锁内添加或替换发送目标；不打开连接，也不关闭被替换的连接。
        /// </summary>
        public void Connect(IServerConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            lock (_clientsSync)
            {
                _clients[connection.ClientId] = connection;
            }
        }

        /// <summary>
        /// 从发送目标表移除该客户端；不关闭连接，也不能撤回已被广播取出的连接引用。
        /// </summary>
        public void Disconnect(ServerClientId clientId)
        {
            lock (_clientsSync)
            {
                _clients.Remove(clientId);
            }
        }

        /// <summary>
        /// 查询管理器当前登记的世界；获取的是借用引用，不转移释放责任。
        /// </summary>
        public bool TryGetWorld(WorldId id, out IWorld world)
        {
            return _worlds.TryGet(id, out world);
        }

        /// <summary>
        /// 先触发创建前 Hook 和委托，再由管理器创建、初始化和登记世界。
        /// 创建前回调失败会中止创建；登记后的通知失败仅记录，不撤销已创建世界。随后广播创建消息。
        /// </summary>
        public IWorld CreateWorld(WorldCreateOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            if (_options != null)
            {
                _options.BeforeCreateWorld.Invoke(options);
                _options.OnBeforeCreateWorld?.Invoke(options);
            }

            var world = _worlds.Create(options);

            if (_options != null)
            {
                PublishLifecycleNotification(
                    () => _options.WorldCreated.Invoke(world),
                    "[HostRuntime] WorldCreated hook failed");
                PublishLifecycleNotification(
                    () => _options.OnWorldCreated?.Invoke(world),
                    "[HostRuntime] OnWorldCreated callback failed");
            }

            Broadcast(new WorldCreatedMessage(world.Id, world.WorldType));
            return world;
        }

        /// <summary>
        /// 交由管理器销毁指定世界，未找到时返回假；成功后通知并广播世界销毁。
        /// 管理器抛出异常时不触发销毁通知；销毁后的通知失败仅记录，不恢复世界。
        /// </summary>
        public bool DestroyWorld(WorldId id)
        {
            if (!_worlds.Destroy(id)) return false;

            if (_options != null)
            {
                PublishLifecycleNotification(
                    () => _options.WorldDestroyed.Invoke(id),
                    "[HostRuntime] WorldDestroyed hook failed");
                PublishLifecycleNotification(
                    () => _options.OnWorldDestroyed?.Invoke(id),
                    "[HostRuntime] OnWorldDestroyed callback failed");
            }

            Broadcast(new WorldDestroyedMessage(id));
            return true;
        }

        /// <summary>
        /// 以调用方传入的逻辑秒数执行前置回调，再读推进门禁；门禁拒绝时跳过世界推进和后置回调。
        /// 宿主推进链上的异常被记录并停止本次剩余阶段，不撤销已完成的工作；返回不代表任何世界已提交。
        /// </summary>
        public void Tick(float deltaTime)
        {
            try
            {
                if (_options != null)
                {
                    _options.PreTick.Invoke(deltaTime);
                    _options.OnPreTick?.Invoke(deltaTime);
                }

                var shouldRunWorldTick =
                    !_features.TryGetFeature<IHostRuntimeTickGate>(out var tickGate) ||
                    tickGate == null ||
                    tickGate.ShouldRunWorldTick;
                if (shouldRunWorldTick)
                {
                    _worlds.Tick(deltaTime);
                }

                if (shouldRunWorldTick && _options != null)
                {
                    _options.PostTick.Invoke(deltaTime);
                    _options.OnPostTick?.Invoke(deltaTime);
                }
            }
            catch (Exception ex)
            {
                Log.Exception(ex, "[HostRuntime] Tick failed");
            }
        }

        /// <summary>
        /// 复制当前连接引用，在锁外逐个发送同一个非空消息，并隔离各连接的发送链异常。
        /// 不保证目标顺序或送达；回调不得把共享消息当作某个连接独有的可变数据。
        /// </summary>
        public void Broadcast(ServerMessage message)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));

            IServerConnection[] clients;
            /*
             * 锁只保护连接引用快照；在锁外执行发送，避免订阅回调或连接实现占用连接表锁。
             */
            lock (_clientsSync)
            {
                clients = new IServerConnection[_clients.Count];
                _clients.Values.CopyTo(clients, 0);
            }

            foreach (var c in clients)
            {
                try
                {
                    SendTo(c, message);
                }
                catch (Exception ex)
                {
                    Log.Exception(ex, $"[HostRuntime] Broadcast SendTo failed: clientId={c.ClientId.Value} messageType={message.GetType().Name}");
                }
            }
        }

        /// <summary>
        /// 在调用线程对指定连接执行发送前回调、发送及发送后回调，不要求连接已登记。
        /// 发送本身抛出的异常会记录并跳过后置回调；前后回调异常由直接调用方处理。
        /// </summary>
        public void SendTo(IServerConnection connection, ServerMessage message)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (message == null) throw new ArgumentNullException(nameof(message));

            if (_options != null)
            {
                _options.BeforeSendMessage.Invoke(connection.ClientId, message);
                _options.OnBeforeSendMessage?.Invoke(connection.ClientId, message);
            }

            try
            {
                connection.Send(message);
            }
            catch (Exception ex)
            {
                Log.Exception(ex, $"[HostRuntime] Connection.Send failed: clientId={connection.ClientId.Value} messageType={message.GetType().Name}");
                return;
            }

            if (_options != null)
            {
                _options.AfterSendMessage.Invoke(connection.ClientId, message);
                _options.OnAfterSendMessage?.Invoke(connection.ClientId, message);
            }
        }

        private static void PublishLifecycleNotification(Action notification, string failureMessage)
        {
            try
            {
                notification();
            }
            catch (Exception ex)
            {
                Log.Exception(ex, failureMessage);
            }
        }
    }
}
