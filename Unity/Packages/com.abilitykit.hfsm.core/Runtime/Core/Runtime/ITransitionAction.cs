#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 定义一次正式转换前后的同步动作钩子。
    /// </summary>
    public interface ITransitionAction<in TOwner>
    {
        /// <summary>
        /// 在已选中的转换改变活动状态前执行；不用于判断转换是否成立。
        /// </summary>
        void BeforeTransition(TOwner owner, in TransitionContext context);

        /// <summary>
        /// 在转换路径完成相应的退出或进入操作后执行。
        /// </summary>
        void AfterTransition(TOwner owner, in TransitionContext context);
    }
}
