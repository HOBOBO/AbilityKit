using System;
using System.Collections.Generic;

namespace AbilityKit.EnvironmentModel
{
/// <summary>
/// 环境 Profile 机制的注册表与扩展协议。项目通过 <see cref="AddConcern"/> 与 <see cref="AddProfile"/>
/// 声明自己的 taxonomy——关注点（含取值域）与具名 Profile。这种声明是数据、不是框架代码：框架从不硬编码任何关注点、取值或场景。
///
/// <para>注册表负责校验整个 Catalog（未知关注点、越界取值、悬空基础 Profile、基础环、非法原语），
/// 并把一个 Profile id 解析成扁平的 <see cref="ResolvedEnvironmentProfile"/>（可选地经 expander 把常用组展开成原语）。</para>
/// </summary>
public sealed class EnvironmentProfileCatalog
{
    private readonly Dictionary<string, EnvironmentConcern> _concerns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EnvironmentProfile> _profiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 声明一个项目关注点；按不区分大小写的规则拒绝重复标识。
    /// </summary>
    public EnvironmentProfileCatalog AddConcern(EnvironmentConcern concern)
    {
        if (concern is null) throw new ArgumentNullException(nameof(concern));
        if (string.IsNullOrWhiteSpace(concern.Id))
            throw new ArgumentException("Concern id is required.", nameof(concern));
        if (_concerns.ContainsKey(concern.Id))
            throw new ArgumentException($"Concern '{concern.Id}' is already registered.", nameof(concern));
        _concerns[concern.Id] = concern;
        return this;
    }

    /// <summary>
    /// 声明一个具名场景配置；按不区分大小写的规则拒绝重复标识。
    /// </summary>
    public EnvironmentProfileCatalog AddProfile(EnvironmentProfile profile)
    {
        if (profile is null) throw new ArgumentNullException(nameof(profile));
        if (string.IsNullOrWhiteSpace(profile.Id))
            throw new ArgumentException("Profile id is required.", nameof(profile));
        if (_profiles.ContainsKey(profile.Id))
            throw new ArgumentException($"Profile '{profile.Id}' is already registered.", nameof(profile));
        _profiles[profile.Id] = profile;
        return this;
    }

    /// <summary>
    /// 按不区分大小写的标识查找已声明的关注点；空白、空值或未知标识返回失败。
    /// </summary>
    public bool TryGetConcern(string concernId, out EnvironmentConcern concern)
    {
        concern = null!;
        return !string.IsNullOrWhiteSpace(concernId) && _concerns.TryGetValue(concernId, out concern!);
    }

    /// <summary>
    /// 合并已声明的配置及其基础链，不展开常用组。
    /// </summary>
    public bool TryResolve(string profileId, out ResolvedEnvironmentProfile resolved) =>
        TryResolve(profileId, null, out resolved);

    /// <summary>
    /// 把一个 Profile id 解析成扁平的合并结果。基础到派生依次合并，派生的取值与参数覆盖基础，显式原语依次追加。
    /// 提供 expander 时，合并后的选择仅展开一次，展开结果追加到显式原语之后。
    /// 标识为空值、空白或未知，基础链缺失、成环，任一层集合为空引用，或展开成功却返回空引用时，
    /// 返回失败且不提供部分解析结果。扩展器抛出的异常原样传播；解析不代替整个注册表的配置校验。
    /// </summary>
    public bool TryResolve(string profileId, IEnvironmentGroupExpander? expander, out ResolvedEnvironmentProfile resolved)
    {
        resolved = null!;
        if (string.IsNullOrWhiteSpace(profileId) || !_profiles.TryGetValue(profileId, out var profile))
            return false;

        var chain = new List<EnvironmentProfile>();
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (CollectInheritanceChain(profile, chain, visiting) != InheritanceStatus.Complete)
            return false;

        var selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var primitives = new List<EnvironmentPrimitive>();
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            var layer = chain[index];
            if (layer.Selections is null || layer.Parameters is null || layer.Primitives is null)
                return false;

            foreach (var selection in layer.Selections)
                selections[selection.Key] = selection.Value;
            foreach (var parameter in layer.Parameters)
                parameters[parameter.Key] = parameter.Value;
            primitives.AddRange(layer.Primitives);
        }

        if (expander != null)
        {
            foreach (var selection in selections)
            {
                if (!expander.TryExpand(selection.Key, selection.Value, out var expanded))
                    continue;
                if (expanded is null)
                    return false;
                primitives.AddRange(expanded);
            }
        }

        resolved = new ResolvedEnvironmentProfile
        {
            ProfileId = profileId,
            Selections = selections,
            Parameters = parameters,
            Primitives = primitives,
        };
        return true;
    }

    /// <summary>
    /// 校验关注点、配置集合、原语及继承链；每个独立继承环只报告一次，空列表表示校验通过。
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        foreach (var concern in _concerns.Values)
            ValidateConcern(concern, errors);

        foreach (var profile in _profiles.Values)
            ValidateProfile(profile, errors);

        ValidateInheritanceCycles(errors);

        return errors;
    }

    /// <summary>
    /// 配置校验失败时抛出包含汇总诊断的异常。
    /// </summary>
    public void ThrowIfInvalid()
    {
        var errors = Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException("Invalid environment profile catalog: " + string.Join("; ", errors));
    }

    private static void ValidateConcern(EnvironmentConcern concern, List<string> errors)
    {
        var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in concern.Values ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"concern '{concern.Id}' has an empty value");
                continue;
            }
            if (!distinct.Add(value))
                errors.Add($"concern '{concern.Id}' has duplicate value '{value}'");
        }
        if (distinct.Count == 0)
            errors.Add($"concern '{concern.Id}' has an empty value domain");
    }

    private void ValidateProfile(EnvironmentProfile profile, List<string> errors)
    {
        if (!string.IsNullOrWhiteSpace(profile.BaseProfileId) && !_profiles.ContainsKey(profile.BaseProfileId))
            errors.Add($"profile '{profile.Id}' base '{profile.BaseProfileId}' was not found");

        if (profile.Selections is null)
            errors.Add($"profile '{profile.Id}' selections must not be null");
        else
        {
            ValidateUniqueKeys(profile.Id, "selection", profile.Selections, errors);
            ValidateSelectionValues(profile.Id, profile.Selections, errors);
        }

        if (profile.Parameters is null)
            errors.Add($"profile '{profile.Id}' parameters must not be null");
        else
            ValidateUniqueKeys(profile.Id, "parameter", profile.Parameters, errors);

        if (profile.Primitives is null)
            errors.Add($"profile '{profile.Id}' primitives must not be null");
        else
            ValidatePrimitives(profile.Id, profile.Primitives, errors);
    }

    private static void ValidateUniqueKeys(string profileId, string entryKind,
        IReadOnlyDictionary<string, string> entries, List<string> errors)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in entries.Keys)
        {
            if (!keys.Add(key))
                errors.Add($"profile '{profileId}' has duplicate {entryKind} key '{key}' (case-insensitive)");
        }
    }

    private void ValidateSelectionValues(string profileId, IReadOnlyDictionary<string, string> selections,
        List<string> errors)
    {
        foreach (var selection in selections)
        {
            if (!_concerns.TryGetValue(selection.Key, out var concern))
            {
                errors.Add($"profile '{profileId}' selects unknown concern '{selection.Key}'");
                continue;
            }
            if (concern.Values != null && !concern.ContainsValue(selection.Value))
                errors.Add($"profile '{profileId}' selects value '{selection.Value}' outside concern '{selection.Key}' domain [{string.Join(",", concern.Values)}]");
        }
    }

    private static void ValidatePrimitives(string profileId, IEnumerable<EnvironmentPrimitive> primitives, List<string> errors)
    {
        var index = 0;
        foreach (var primitive in primitives)
        {
            index++;
            if (primitive == null)
            {
                errors.Add($"profile '{profileId}' primitive[{index}] is null");
                continue;
            }

            switch (primitive)
            {
                case SpawnPrimitive spawn:
                    if (string.IsNullOrWhiteSpace(spawn.EntityKind))
                        errors.Add($"profile '{profileId}' primitive[{index}] spawn entityKind is required");
                    if (spawn.Count < 1)
                        errors.Add($"profile '{profileId}' primitive[{index}] spawn count must be >= 1");
                    break;
                case ObstaclePrimitive obstacle:
                    if (string.IsNullOrWhiteSpace(obstacle.Shape))
                        errors.Add($"profile '{profileId}' primitive[{index}] obstacle shape is required");
                    if (obstacle.Size.X < 0 || obstacle.Size.Y < 0 || obstacle.Size.Z < 0)
                        errors.Add($"profile '{profileId}' primitive[{index}] obstacle size must be non-negative");
                    break;
                case TagPrimitive tag:
                    if (string.IsNullOrWhiteSpace(tag.TargetAlias))
                        errors.Add($"profile '{profileId}' primitive[{index}] tag targetAlias is required");
                    if (string.IsNullOrWhiteSpace(tag.Tag))
                        errors.Add($"profile '{profileId}' primitive[{index}] tag value is required");
                    break;
                case ModifierPrimitive modifier:
                    if (string.IsNullOrWhiteSpace(modifier.TargetAlias))
                        errors.Add($"profile '{profileId}' primitive[{index}] modifier targetAlias is required");
                    if (string.IsNullOrWhiteSpace(modifier.Operation))
                        errors.Add($"profile '{profileId}' primitive[{index}] modifier operation is required");
                    break;
            }
        }
    }

    private void ValidateInheritanceCycles(List<string> errors)
    {
        var checkedProfiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var chain = new List<EnvironmentProfile>();

        foreach (var profile in _profiles.Values)
        {
            if (CollectInheritanceChain(profile, chain, visiting, checkedProfiles) == InheritanceStatus.Cycle)
            {
                errors.Add($"profile '{profile.Id}' participates in a base-profile cycle");
            }

            foreach (var layer in chain)
            {
                checkedProfiles.Add(layer.Id);
                visiting.Remove(layer.Id);
            }
            chain.Clear();
        }
    }

    private InheritanceStatus CollectInheritanceChain(
        EnvironmentProfile profile,
        List<EnvironmentProfile> chain,
        HashSet<string> visiting,
        HashSet<string>? checkedProfiles = null)
    {
        while (checkedProfiles == null || !checkedProfiles.Contains(profile.Id))
        {
            if (!visiting.Add(profile.Id))
                return InheritanceStatus.Cycle;

            chain.Add(profile);
            if (string.IsNullOrWhiteSpace(profile.BaseProfileId))
                return InheritanceStatus.Complete;
            if (!_profiles.TryGetValue(profile.BaseProfileId, out var parent))
                return InheritanceStatus.MissingBase;
            profile = parent;
        }

        return InheritanceStatus.Complete;
    }

    /// <summary>
    /// 标识配置继承链是否完整，或因缺失基配置、循环引用而中断。
    /// </summary>
    private enum InheritanceStatus
    {
        Complete,
        MissingBase,
        Cycle,
    }
}
}
