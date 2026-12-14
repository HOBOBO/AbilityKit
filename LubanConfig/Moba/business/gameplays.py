"""Projection of battle start enum values into the runtime document."""

from relations import ReferenceSpec


class Rule:
    def nested_relations(self):
        return [ReferenceSpec("battle_start", "Players[].HeroId", "characters", required=True),
                ReferenceSpec("battle_start", "Players[].BrainId", "brains"),
                ReferenceSpec("battle_start", "Players[].AttributeTemplateId", "attribute_templates", required=True),
                ReferenceSpec("battle_start", "Players[].BasicAttackSkillId", "skills", required=True),
                ReferenceSpec("battle_start", "Players[].SkillIds", "skills", required=True)]

    def references(self):
        return ({"gameplays": {"MapId": "battle_maps", "TriggerIds": "triggers"}}, set())

    def validate(self, context):
        for startup in context.tables["battle_start"]:
            for player in startup["Players"]:
                if player["Level"] <= 0 or not player["SkillIds"]:
                    raise ValueError(f"battle_start/{startup['RowId']}/{player['PlayerId']}: positive Level and non-empty SkillIds are required")
        gameplays = context.tables.get("gameplays") or []
        if not gameplays:
            raise ValueError("gameplays: table is empty")
        for gameplay in gameplays:
            identifier = gameplay.get("Id")
            if not gameplay.get("MapId"):
                raise ValueError("gameplays/%s: MapId is required" % identifier)

    def normalize(self, table, row):
        if isinstance(row.get("RunMode"), int) and "Network" in row:
            row["RunMode"] = ("Normal", "Record", "Replay")[row["RunMode"]]
        if isinstance(row.get("SyncMode"), int) and "Network" in row:
            row["SyncMode"] = ("Lockstep", "SnapshotAuthority", "StateSync", "Hybrid")[row["SyncMode"]]
        return row
