#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{

    /// <summary>
    /// 定义候选转换的条件；实现应无副作用，并对同样的输入给出确定结果。
    /// </summary>
    public interface ITransitionCondition<in TOwner>
    {
        /// <summary>
        /// 根据所有者与当前转换上下文判断候选是否满足条件。
        /// </summary>
        bool Evaluate(TOwner owner, in TransitionContext context);
    }
}
