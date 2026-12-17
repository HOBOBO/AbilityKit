using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 按当前推进上下文同步判断条件，返回条件是否成立。
    /// </summary>
    public delegate bool ActionBehaviourPredicate(in ActionBehaviourContext context);
}
