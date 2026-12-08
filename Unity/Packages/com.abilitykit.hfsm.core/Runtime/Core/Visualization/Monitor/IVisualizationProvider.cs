// ============================================================================
// Core Visualization Interfaces - 运行时可视化核心接口
// 与具体实现无关的抽象定义
// ============================================================================

using System;
using System.Collections.Generic;

namespace AbilityKit.HFSM.Visualization
{
    /// <summary>
    /// 状态节点信息
    /// </summary>
    public struct StateNodeInfo
    {
        /// <summary>
        /// 状态名称
        /// </summary>
        public string name;

        /// <summary>
        /// 完整路径
        /// </summary>
        public string path;

        /// <summary>
        /// 父状态路径（空表示根级别）
        /// </summary>
        public string parentPath;

        /// <summary>
        /// 是否为状态机（包含子状态）
        /// </summary>
        public bool isStateMachine;

        /// <summary>
        /// 是否激活
        /// </summary>
        public bool isActive;

        /// <summary>
        /// 是否正在进入
        /// </summary>
        public bool isEntering;

        /// <summary>
        /// 是否正在退出
        /// </summary>
        public bool isExiting;

        /// <summary>
        /// 激活持续时间
        /// </summary>
        public float activeDuration;

        /// <summary>
        /// 进入次数
        /// </summary>
        public int enterCount;

        /// <summary>
        /// 嵌套层级（用于布局）
        /// </summary>
        public int nestingLevel;

        /// <summary>
        /// 计算后的位置（由布局引擎设置）
        /// </summary>
        public float x, y;

        /// <summary>
        /// 节点尺寸
        /// </summary>
        public float width, height;
    }

    /// <summary>
    /// Runtime status of one action node inside a state behavior tree.
    /// </summary>
    public enum BehaviorNodeStatus
    {
        Inactive,
        Running,
        Success,
        Failure,
        Cancelled
    }

    /// <summary>
    /// Debug information for a behavior node. StatePath identifies its owning HFSM state.
    /// </summary>
    public struct BehaviorNodeInfo
    {
        public string statePath;
        public string id;
        public string parentId;
        public string name;
        public string typeName;
        public BehaviorNodeStatus status;
        public bool isActive;
        public int executionCount;
        public float elapsedTime;
    }

    /// <summary>
    /// 转换/连线信息
    /// </summary>
    public struct TransitionInfo
    {
        /// <summary>
        /// 定义中的所属子机与转移标识；旧观察提供者可不提供。
        /// </summary>
        public string machineId, transitionId;

        /// <summary>
        /// 源状态路径
        /// </summary>
        public string fromPath;

        /// <summary>
        /// 目标状态路径
        /// </summary>
        public string toPath;

        /// <summary>
        /// 条件描述
        /// </summary>
        public string conditionDescription;

        /// <summary>
        /// Whether this transition originates from the machine's any-state set.
        /// </summary>
        public bool isFromAny;

        /// <summary>
        /// Whether this transition bypasses the active state's exit-time requirement.
        /// </summary>
        public bool forceInstantly;

        /// <summary>
        /// 是否可以发生
        /// </summary>
        public bool canTransition;

        /// <summary>
        /// 最后转换时间
        /// </summary>
        public float lastTransitionTime;

        /// <summary>
        /// 计算后的起点位置
        /// </summary>
        public float fromX, fromY;

        /// <summary>
        /// 计算后的终点位置
        /// </summary>
        public float toX, toY;
    }

    /// <summary>
    /// 参数信息
    /// </summary>
    public struct ParameterInfo
    {
        /// <summary>
        /// 参数名称
        /// </summary>
        public string name;

        /// <summary>
        /// 参数类型
        /// </summary>
        public ParameterType type;

        /// <summary>
        /// 是否为触发器
        /// </summary>
        public bool isTrigger;

        /// <summary>
        /// 当前值（根据类型使用对应字段）
        /// </summary>
        public bool boolValue;
        public int intValue;
        public float floatValue;
    }

    /// <summary>
    /// 参数类型
    /// </summary>
    public enum ParameterType
    {
        Bool,
        Int,
        Float,
        Trigger
    }

    /// <summary>
    /// 状态转换历史记录
    /// </summary>
    public struct StateTransitionRecord
    {
        /// <summary>
        /// 已完成转移的定义标识；不从端点推测。
        /// </summary>
        public string machineId, transitionId;

        /// <summary>
        /// 时间戳
        /// </summary>
        public float timestamp;

        /// <summary>
        /// 源状态路径
        /// </summary>
        public string fromPath;

        /// <summary>
        /// 目标状态路径
        /// </summary>
        public string toPath;

        /// <summary>
        /// 触发条件
        /// </summary>
        public string trigger;

        /// <summary>
        /// 相对当前时间
        /// </summary>
        public float timeAgo;
    }

    /// <summary>
    /// FSM 快照 - 完整的状态机状态信息
    /// </summary>
    public class FsmSnapshot
    {
        /// <summary>
        /// 注册的名称
        /// </summary>
        public string name;

        /// <summary>
        /// FSM 类型名称
        /// </summary>
        public string typeName;

        /// <summary>
        /// 采样时的运行时帧号；提供者没有帧时钟时为 0。
        /// </summary>
        public int frame;

        /// <summary>
        /// 采样时的运行时时钟（Q32.32 raw）；不可用时为 0。
        /// </summary>
        public long timeRaw;

        /// <summary>
        /// 运行中定义的稳定哈希；不可用时为 0。
        /// </summary>
        public long definitionHash;

        /// <summary>
        /// 状态节点列表
        /// </summary>
        public List<StateNodeInfo> states;

        /// <summary>
        /// 转换列表
        /// </summary>
        public List<TransitionInfo> transitions;

        /// <summary>
        /// 参数列表
        /// </summary>
        public List<ParameterInfo> parameters;

        /// <summary>
        /// 当前激活的状态路径
        /// </summary>
        public List<string> activeStatePaths;

        /// <summary>
        /// States that are waiting to be entered after their current machine grants exit.
        /// </summary>
        public List<string> pendingStatePaths;

        /// <summary>
        /// Active states whose machines currently have a delayed transition pending.
        /// </summary>
        public List<string> exitingStatePaths;

        /// <summary>
        /// 转换历史
        /// </summary>
        public List<StateTransitionRecord> history;

        /// <summary>
        /// Runtime behavior tree node states.
        /// </summary>
        public List<BehaviorNodeInfo> behaviorNodes;

        /// <summary>
        /// 快照时间
        /// </summary>
        public float snapshotTime;

        public FsmSnapshot()
        {
            states = new List<StateNodeInfo>();
            transitions = new List<TransitionInfo>();
            parameters = new List<ParameterInfo>();
            activeStatePaths = new List<string>();
            pendingStatePaths = new List<string>();
            exitingStatePaths = new List<string>();
            history = new List<StateTransitionRecord>();
            behaviorNodes = new List<BehaviorNodeInfo>();
        }

        /// <summary>
        /// 根据路径查找状态
        /// </summary>
        public StateNodeInfo? FindState(string path)
        {
            for (int i = 0; i < states.Count; i++)
            {
                if (states[i].path == path)
                    return states[i];
            }
            return null;
        }

        /// <summary>
        /// 检查状态是否激活
        /// </summary>
        public bool IsStateActive(string path)
        {
            return activeStatePaths.Contains(path);
        }

        /// <summary>
        /// 获取根级别的状态
        /// </summary>
        public IEnumerable<StateNodeInfo> GetRootStates()
        {
            for (int i = 0; i < states.Count; i++)
            {
                if (string.IsNullOrEmpty(states[i].parentPath))
                    yield return states[i];
            }
        }
    }

    /// <summary>
    /// 可视化数据提供者接口
    /// FSM 实现此接口以提供可视化数据
    /// </summary>
    public interface IVisualizationProvider
    {
        /// <summary>
        /// 获取快照
        /// </summary>
        FsmSnapshot GetSnapshot();

        /// <summary>
        /// 获取当前激活状态
        /// </summary>
        IEnumerable<string> GetActiveStatePaths();

        /// <summary>
        /// 获取参数
        /// </summary>
        IEnumerable<ParameterInfo> GetParameters();

        /// <summary>
        /// 获取状态结构树
        /// </summary>
        IEnumerable<(string name, string parentPath, bool isStateMachine)> GetStateStructure();

        /// <summary>
        /// 获取转换列表
        /// </summary>
        IEnumerable<TransitionInfo> GetTransitions();

        /// <summary>
        /// 记录转换
        /// </summary>
        void RecordTransition(string fromPath, string toPath, string trigger);

        /// <summary>
        /// 获取转换历史
        /// </summary>
        IEnumerable<StateTransitionRecord> GetHistory(int maxCount = 50);
    }

    /// <summary>
    /// 布局计算器接口
    /// </summary>
    public interface ILayoutCalculator
    {
        /// <summary>
        /// 计算布局
        /// </summary>
        void CalculateLayout(FsmSnapshot snapshot, float canvasWidth, float canvasHeight);

        /// <summary>
        /// 更新单个节点位置
        /// </summary>
        void UpdateNodePosition(FsmSnapshot snapshot, string path, float x, float y);
    }
}
