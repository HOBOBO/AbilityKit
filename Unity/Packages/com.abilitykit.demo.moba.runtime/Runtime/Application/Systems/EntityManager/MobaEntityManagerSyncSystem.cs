using System;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.World;
using AbilityKit.Ability.World.Services;
using AbilityKit.Demo.Moba;

namespace AbilityKit.Demo.Moba.Systems.EntityManager
{
    [WorldSystem(order: MobaSystemOrder.EntityManagerSync, Phase = WorldSystemPhase.PreExecute)]
    public sealed class MobaEntityManagerSyncSystem : WorldSystemBase
    {
        private MobaEntityManager _entities;
        private global::Entitas.IGroup<global::ActorEntity> _group;

        public MobaEntityManagerSyncSystem(global::Entitas.IContexts contexts, IWorldResolver services)
            : base(contexts, services)
        {
        }

        protected override void OnInit()
        {
            Services.TryResolve(out _entities);
            _group = Contexts.Actor().GetGroup(global::ActorMatcher.AllOf(
                global::ActorComponentsLookup.ActorId,
                global::ActorComponentsLookup.Team,
                global::ActorComponentsLookup.EntityMainType,
                global::ActorComponentsLookup.UnitSubType,
                global::ActorComponentsLookup.OwnerPlayerId));
        }

        protected override void OnExecute()
        {
            if (_entities == null) return;
            global::ActorEntity[] arr;
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.entity.group"))
#endif
                arr = _group.GetEntities();
            if (arr == null || arr.Length == 0) return;

            for (int i = 0; i < arr.Length; i++)
            {
                var e = arr[i];
                if (e == null) continue;
#if NET10_0_OR_GREATER
                using (AbilityKit.Diagnostics.ThreadStage.Begin("moba.entity.register"))
#endif
                    _entities.TryRegisterFromEntity(e);
            }
        }
    }
}

