using System;
using System.Collections.Generic;
using AbilityKit.Game.Battle.Presentation.Features.Settlement;
using UnityEngine;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 玩法 HUD 消费者，负责自己创建的 UI 和状态订阅。
    /// 宿主在部分绑定失败时也会调用 Dispose；不得释放借用的根节点或其他消费者的 UI。
    /// </summary>
    internal interface IGameplayHudModule : IDisposable
    {
        /// <summary>
        /// 在借用的根节点下创建本模块 UI 并订阅表现状态，失败时保留可释放的资源引用。
        /// </summary>
        void Bind(RectTransform root, BattleGameplayPresentationState state);

        /// <summary>
        /// 更新本地角色绑定；首次调用属于模块交接前的准备，后续调用沿宿主 Tick 执行。
        /// </summary>
        void SetLocalActorId(int actorId);
    }

    internal sealed class GameplayPresentationModuleRegistry
    {
        public static readonly GameplayPresentationModuleRegistry Default = CreateStandard();

        public static GameplayPresentationModuleRegistry CreateStandard() =>
            new GameplayPresentationModuleRegistry()
                .RegisterProjection("team_deathmatch", () => new TeamDeathmatchProjectionModule())
                .RegisterHud("team_deathmatch", () => new TeamDeathmatchHudModule())
                .RegisterSettlement("team_deathmatch", () => new BattleEndSettlementFeature());

        private readonly Dictionary<string, Func<IGameplayHudModule>> _hud =
            new Dictionary<string, Func<IGameplayHudModule>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<IGameplayProjectionModule>> _projection =
            new Dictionary<string, Func<IGameplayProjectionModule>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<IGamePhaseFeature>> _settlement =
            new Dictionary<string, Func<IGamePhaseFeature>>(StringComparer.Ordinal);

        public GameplayPresentationModuleRegistry RegisterProjection(string id,
            Func<IGameplayProjectionModule> factory)
        {
            if (string.IsNullOrWhiteSpace(id) || factory == null || _projection.ContainsKey(id))
                throw new ArgumentException("Invalid or duplicate gameplay projection module: " + id);
            _projection.Add(id, factory);
            return this;
        }

        /// <summary>
        /// 创建投影模块；未注册或工厂返回空值时报告模块标识，工厂异常原样传播。
        /// </summary>
        public IGameplayProjectionModule CreateProjection(string id) =>
            Create(_projection, id, "projection");

        public GameplayPresentationModuleRegistry RegisterHud(string id, Func<IGameplayHudModule> factory)
        {
            if (string.IsNullOrWhiteSpace(id) || factory == null || _hud.ContainsKey(id))
                throw new ArgumentException("Invalid or duplicate gameplay HUD module: " + id);
            _hud.Add(id, factory);
            return this;
        }

        public GameplayPresentationModuleRegistry RegisterSettlement(string id, Func<IGamePhaseFeature> factory)
        {
            if (string.IsNullOrWhiteSpace(id) || factory == null || _settlement.ContainsKey(id))
                throw new ArgumentException("Invalid or duplicate gameplay settlement module: " + id);
            _settlement.Add(id, factory);
            return this;
        }

        /// <summary>
        /// 创建 HUD 模块；未注册或工厂返回空值时报告模块标识，工厂异常原样传播。
        /// 成功返回后由宿主负责模块生命周期；返回前创建的资源仍由工厂负责。
        /// </summary>
        public IGameplayHudModule CreateHud(string id) =>
            Create(_hud, id, "HUD");

        /// <summary>
        /// 创建结算模块；未注册或工厂返回空值时报告模块标识，工厂异常原样传播。
        /// </summary>
        public IGamePhaseFeature CreateSettlement(string id) =>
            Create(_settlement, id, "settlement");

        /*
         * 注册校验不执行工厂；实际创建时统一报告空结果，保留模块种类和标识，
         * 让宿主按原失败清理路径撤销订阅，而不是在稍后的 Bind 中出现空引用。
         */
        private static T Create<T>(Dictionary<string, Func<T>> factories, string id, string kind)
            where T : class
        {
            if (string.IsNullOrWhiteSpace(id) || !factories.TryGetValue(id, out var factory))
                throw new InvalidOperationException($"Gameplay {kind} module is missing: {id}");
            return factory() ?? throw new InvalidOperationException(
                $"Gameplay {kind} module factory returned null: {id}");
        }

        public void Validate(GameplayPresentationProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!_projection.ContainsKey(profile.ProjectionModuleId))
                throw new InvalidOperationException($"Gameplay {profile.GameplayId} projection module is missing: {profile.ProjectionModuleId}");
            if (!_hud.ContainsKey(profile.HudModuleId))
                throw new InvalidOperationException($"Gameplay {profile.GameplayId} HUD module is missing: {profile.HudModuleId}");
            if (!_settlement.ContainsKey(profile.SettlementModuleId))
                throw new InvalidOperationException($"Gameplay {profile.GameplayId} settlement module is missing: {profile.SettlementModuleId}");
        }

        public void ValidateCatalog(GameplayPresentationProfileCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            foreach (var profile in catalog.Profiles)
                Validate(profile);
        }
    }

}
