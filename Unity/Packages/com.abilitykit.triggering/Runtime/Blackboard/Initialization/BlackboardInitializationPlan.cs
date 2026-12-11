using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 区分进程级板与按所有者创建的板，只解释初始化配置范围。
    /// </summary>
    public static class BlackboardInitializationScopes
    {
        /// <summary>
        /// 初始化由宿主直接装配的全局黑板。
        /// </summary>
        public const string Global = "global";
        /// <summary>
        /// 为每个所有者分别应用初始化模板。
        /// </summary>
        public const string Owner = "owner";

        /// <summary>
        /// 判断给定配置是否适用于全局装配。
        /// </summary>
        public static bool IsGlobal(string scope)
        {
            return string.IsNullOrWhiteSpace(scope) ||
                   string.Equals(scope, Global, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 判断给定配置是否适用于所有者装配。
        /// </summary>
        public static bool IsOwner(string scope)
        {
            return string.Equals(scope, Owner, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(scope, "owner_bound", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(scope, "ownerbound", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 保存一个黑板的板标识、归属和键初始声明；不保存运行时值。
    /// </summary>
    [Serializable]
    public sealed class BlackboardInitializationPlan
    {
        /// <summary>
        /// 初始化后供解析器索引黑板的标识。
        /// </summary>
        public int BoardId;
        /// <summary>
        /// 配置与诊断中用于识别黑板的名称。
        /// </summary>
        public string Name;
        /// <summary>
        /// 确定模板装配到全局还是所有者范围。
        /// </summary>
        public string Scope;
        /// <summary>
        /// 初始化描述携带的所有者标识信息。
        /// </summary>
        public string OwnerId;
        /// <summary>
        /// 需在黑板创建时声明并按类型初始化的键列表。
        /// </summary>
        public List<BlackboardInitializationKey> Keys = new List<BlackboardInitializationKey>();
    }

    /// <summary>
    /// 保存一个键的声明及按类型选择的初始值槽。
    /// </summary>
    [Serializable]
    public sealed class BlackboardInitializationKey
    {
        /// <summary>
        /// 黑板内用于读写初始值的键标识。
        /// </summary>
        public int KeyId;
        /// <summary>
        /// 此键在配置与诊断中的名称。
        /// </summary>
        public string Name;
        /// <summary>
        /// 选择声明的类型和用于初始化的值槽。
        /// </summary>
        public BlackboardKeyType Type;
        /// <summary>
        /// 初始化整数键时使用的数值。
        /// </summary>
        public int IntValue;
        /// <summary>
        /// 初始化布尔键时使用的逻辑值。
        /// </summary>
        public bool BoolValue;
        /// <summary>
        /// 初始化单精度键时使用的数值。
        /// </summary>
        public float FloatValue;
        /// <summary>
        /// 初始化双精度键时使用的数值。
        /// </summary>
        public double DoubleValue;
        /// <summary>
        /// 初始化字符串键时使用的文本。
        /// </summary>
        public string StringValue;
        /// <summary>
        /// 初始化时登记的读取许可。
        /// </summary>
        public bool CanRead = true;
        /// <summary>
        /// 初始化时登记的写入许可。
        /// </summary>
        public bool CanWrite = true;
    }

    /// <summary>
    /// 将匹配范围的模板装配为运行时黑板；不负责推进触发器。
    /// </summary>
    public static class BlackboardInitialization
    {
        /// <summary>
        /// 筛选指定范围的模板并注册初始化后的黑板，已存在时按替换选项处理。
        /// </summary>
        public static void Apply(
            IEnumerable<BlackboardInitializationPlan> plans,
            IMutableBlackboardResolver resolver,
            bool replaceExisting = true)
        {
            Apply(plans, resolver, scope: null, replaceExisting: replaceExisting);
        }

        /// <summary>
        /// 筛选指定范围的模板并注册初始化后的黑板，已存在时按替换选项处理。
        /// </summary>
        public static void Apply(
            IEnumerable<BlackboardInitializationPlan> plans,
            IMutableBlackboardResolver resolver,
            string scope,
            bool replaceExisting = true)
        {
            if (plans == null) return;
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));

            foreach (var plan in plans)
            {
                if (plan == null || plan.BoardId == 0) continue;
                if (!MatchesScope(plan.Scope, scope)) continue;
                if (!replaceExisting && resolver.TryResolve(plan.BoardId, out _)) continue;

                var keys = plan.Keys;
                var board = new DictionaryBlackboard(keys != null ? keys.Count : 0);
                if (keys != null)
                {
                    for (var i = 0; i < keys.Count; i++)
                    {
                        ApplyKey(board, keys[i]);
                    }
                }

                resolver.Register(plan.BoardId, board);
            }
        }

        private static bool MatchesScope(string planScope, string requestedScope)
        {
            if (string.IsNullOrWhiteSpace(requestedScope)) return true;
            if (BlackboardInitializationScopes.IsGlobal(requestedScope))
                return BlackboardInitializationScopes.IsGlobal(planScope);
            if (BlackboardInitializationScopes.IsOwner(requestedScope))
                return BlackboardInitializationScopes.IsOwner(planScope);
            return string.Equals(planScope, requestedScope, StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplyKey(DictionaryBlackboard board, BlackboardInitializationKey key)
        {
            if (key == null || key.KeyId == 0) return;
            board.DefineKey(key.KeyId, key.Type, key.CanRead, key.CanWrite);
            switch (key.Type)
            {
                case BlackboardKeyType.Bool:
                    board.SetBool(key.KeyId, key.BoolValue);
                    break;
                case BlackboardKeyType.Int:
                    board.SetInt(key.KeyId, key.IntValue);
                    break;
                case BlackboardKeyType.Float:
                    board.SetFloat(key.KeyId, key.FloatValue);
                    break;
                case BlackboardKeyType.Double:
                    board.SetDouble(key.KeyId, key.DoubleValue);
                    break;
                case BlackboardKeyType.String:
                    board.SetString(key.KeyId, key.StringValue ?? string.Empty);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unsupported Blackboard initialization type: {key.Type}. keyId={key.KeyId}");
            }
        }
    }
}
