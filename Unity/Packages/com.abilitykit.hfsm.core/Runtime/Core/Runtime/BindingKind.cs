#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{
    /// <summary>
    /// 区分绑定目录中的元数据类别，同一个键可用于不同种类。
    /// </summary>
    public enum BindingKind
    {
        /// <summary>
        /// 描述提供运行时状态行为的绑定。
        /// </summary>
        State = 0,
        /// <summary>
        /// 描述用于转换候选求值的条件绑定。
        /// </summary>
        Condition = 1,
        /// <summary>
        /// 描述提供转换前后动作的绑定。
        /// </summary>
        Action = 2,
    }
}
