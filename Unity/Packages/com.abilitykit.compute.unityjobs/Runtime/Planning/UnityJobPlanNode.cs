namespace AbilityKit.Compute.UnityJobs
{
    /// <summary>
    /// 保存构建时确定的节点名称及直接前驱下标。
    /// </summary>
    internal sealed class UnityJobPlanNode
    {
        internal UnityJobPlanNode(string name, int[] dependencies)
        {
            Name = name;
            Dependencies = dependencies;
        }

        internal string Name { get; }
        internal int[] Dependencies { get; }
    }
}
