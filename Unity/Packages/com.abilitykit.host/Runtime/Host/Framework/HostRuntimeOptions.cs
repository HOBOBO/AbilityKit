using System;
using AbilityKit.Ability.Host.Hooks;
using AbilityKit.Ability.Host.Transport;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Framework
{
    /// <summary>
    /// 保存同一宿主使用的可变回调集合；每阶段先运行排序 Hook，再运行对应附加委托。
    /// 回调在触发宿主操作的线程执行，运行期间不得修改正在遍历的 Hook。
    /// </summary>
    public sealed class HostRuntimeOptions
    {
        /// <summary>
        /// 创建前接收原选项，可补齐装配参数；异常会阻止管理器创建世界。
        /// </summary>
        public readonly Hook<WorldCreateOptions> BeforeCreateWorld = new Hook<WorldCreateOptions>();
        /// <summary>
        /// 世界已登记、尚未广播时接收借用的实例，不接管其生命周期。
        /// </summary>
        public readonly Hook<IWorld> WorldCreated = new Hook<IWorld>();
        /// <summary>
        /// 管理器成功销毁世界后收到的标识通知，不提供已释放实例。
        /// </summary>
        public readonly Hook<WorldId> WorldDestroyed = new Hook<WorldId>();

        /// <summary>
        /// 在读取运行时门禁之前执行，参数为本次请求推进的逻辑秒数。
        /// </summary>
        public readonly Hook<float> PreTick = new Hook<float>();
        /// <summary>
        /// 在获准的世界管理器步进返回后执行，参数为该次逻辑秒数，不是逐世界提交凭据。
        /// </summary>
        public readonly Hook<float> PostTick = new Hook<float>();

        /// <summary>
        /// 对每个目标在实际发送前执行；异常会阻止该次发送。
        /// </summary>
        public readonly Hook<ServerClientId, ServerMessage> BeforeSendMessage = new Hook<ServerClientId, ServerMessage>();
        /// <summary>
        /// 连接发送方法正常返回后执行；不代表目标已经收到消息。
        /// </summary>
        public readonly Hook<ServerClientId, ServerMessage> AfterSendMessage = new Hook<ServerClientId, ServerMessage>();

        /// <summary>
        /// 创建前 Hook 正常完成后调用的可空委托，仍可修改本次创建选项。
        /// </summary>
        public Action<WorldCreateOptions> OnBeforeCreateWorld;
        /// <summary>
        /// 创建后附加通知；与同阶段 Hook 分别隔离异常，早于消息广播。
        /// </summary>
        public Action<IWorld> OnWorldCreated;
        /// <summary>
        /// 销毁后附加通知；与同阶段 Hook 分别隔离异常，早于消息广播。
        /// </summary>
        public Action<WorldId> OnWorldDestroyed;

        /// <summary>
        /// 前置 Hook 正常完成后调用，仍在读取推进门禁之前。
        /// </summary>
        public Action<float> OnPreTick;
        /// <summary>
        /// 后置 Hook 正常完成后调用；门禁跳过世界推进或前置阶段失败时不会调用。
        /// </summary>
        public Action<float> OnPostTick;

        /// <summary>
        /// 发送前 Hook 正常完成后调用，可阻止尚未执行的发送。
        /// </summary>
        public Action<ServerClientId, ServerMessage> OnBeforeSendMessage;
        /// <summary>
        /// 发送后 Hook 正常完成后调用；其异常不会撤销已经执行的发送。
        /// </summary>
        public Action<ServerClientId, ServerMessage> OnAfterSendMessage;
    }
}
