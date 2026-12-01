import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch

with patch.object(sys, "path", [str(Path(__file__).resolve().parents[1]), *sys.path]):
    from run_moba_training_rollout import MobaTrainingRequestError
    from train_moba_policy import (EDGE_STRAFE_POLICY, MobaRolloutStepError, Scenario, action_for,
                                   sample_sweep_cases)


class EdgeStrafeTests(unittest.TestCase):
    def observation(self, distance, ready=False, enemy_cooldown=300, enemy_id=3):
        return {
            "player": {"actorId": 1, "position": {"x": 0, "y": 0, "z": 0}, "skills": [
                {"slot": 1, "skillId": 1, "remainingCooldownMs": 0 if ready else 300, "castStartConflict": False},
                {"slot": 2, "skillId": 2, "remainingCooldownMs": 300, "castStartConflict": False},
            ]},
            "opponent": {"actorId": 2, "position": {"x": distance, "y": 0, "z": 0}, "skills": [
                {"slot": 1, "skillId": enemy_id, "remainingCooldownMs": enemy_cooldown},
            ]},
        }

    def edge(self, observation, ranges=None):
        return action_for(EDGE_STRAFE_POLICY, observation, 1, 10, (2, 6),
                          opponent_attack_ranges={3: 6} if ranges is None else ranges)

    def baseline(self, observation):
        return action_for("skill-basic-attack", observation, 1, 10, (2, 6))

    def test_strafes_at_inner_boundary_but_not_outside_it(self):
        boundary = 6 * 0.98
        self.assertEqual(self.edge(self.observation(boundary)), {"move": {"x": 0, "z": 1}})
        for distance in (0, boundary + 0.001, 6, 6.1):
            with self.subTest(distance=distance):
                observation = self.observation(distance)
                self.assertEqual(self.edge(observation), self.baseline(observation))

    def test_ready_in_range_attack_blocks_but_ready_shorter_attack_does_not(self):
        observation = self.observation(5, enemy_cooldown=0)
        self.assertEqual(self.edge(observation), self.baseline(observation))
        self.assertEqual(self.edge(observation, {3: 4}), {"move": {"x": 0, "z": 1}})
        observation["opponent"]["skills"].append({"slot": 2, "skillId": 4, "remainingCooldownMs": 0})
        self.assertEqual(self.edge(observation, {3: 4, 4: 5}), self.baseline(observation))

    def test_unknown_opponent_attack_falls_back(self):
        observation = self.observation(5, enemy_id=99)
        self.assertEqual(self.edge(observation), self.baseline(observation))

    def test_player_uses_current_attack_range_instead_of_nominal_range(self):
        observation = self.observation(5.94)
        attack = observation["player"]["skills"][1]
        attack.update(remainingCooldownMs=0, effectiveCastRange=5.5)
        self.assertEqual(self.baseline(observation), {"move": {"x": 1, "z": 0}})
        attack["effectiveCastRange"] = 6
        self.assertEqual(self.baseline(observation)["skill"]["slot"], 2)
        attack["effectiveCastRange"] = None
        with self.assertRaisesRegex(ValueError, "Invalid effective normal attack range"):
            self.baseline(observation)

    def test_edge_strafe_reads_both_actors_effective_ranges(self):
        observation = self.observation(5, enemy_cooldown=0)
        observation["opponent"]["skills"][0]["effectiveCastRange"] = 4
        self.assertEqual(self.edge(observation), {"move": {"x": 0, "z": 1}})
        observation["player"]["skills"][1]["effectiveCastRange"] = 5
        self.assertEqual(self.edge(observation), {"move": {"x": 0, "z": 0}})

    def test_skill_or_basic_attack_submission_protects_original_input(self):
        for distance in (5, 7):
            observation = self.observation(distance, ready=True)
            self.assertIn("skill", self.baseline(observation))
            self.assertEqual(self.edge(observation), self.baseline(observation))
        observation = self.observation(5)
        observation["player"]["skills"][1]["remainingCooldownMs"] = 0
        self.assertEqual(self.edge(observation)["skill"]["slot"], 2)
        self.assertEqual(self.edge(observation), self.baseline(observation))

    def test_opt_in_requires_cast_conflict_field_without_changing_old_baseline(self):
        observation = self.observation(5)
        del observation["player"]["skills"][0]["castStartConflict"]
        self.assertEqual(self.baseline(observation), {"move": {"x": 0, "z": 0}})
        with self.assertRaisesRegex(ValueError, "castStartConflict"):
            self.edge(observation)


class SweepAttemptTests(unittest.TestCase):
    def setUp(self):
        temporary = self.enterContext(TemporaryDirectory())
        self.output = Path(temporary)
        self.journal = self.output / "validation-attempts.ndjson"
        self.case = Scenario("validation-near-vs-3005", "near", (0, 4), 3005)
        self.args = SimpleNamespace(console_dll=Path("Console.dll"), steps=150, skill_slot=1)
        self.base = json.dumps({"playerId": "p1", "players": [
            {"playerId": "p1", "positionX": 0, "positionZ": 0}, {"playerId": "p2", "heroId": 3005},
        ]})

    def sample(self, results):
        with patch("train_moba_policy.MobaTrainingClient"), patch("train_moba_policy.play", side_effect=results):
            return sample_sweep_cases(self.args, self.output, self.base, (30040201, 10), (self.case,),
                                      (101, 202), {"near": ("scripted",)}, split="validation")

    def attempts(self):
        return [json.loads(line) for line in self.journal.read_text(encoding="utf-8").splitlines()]

    def test_known_frame_failure_keeps_other_samples_but_refuses_partial_split(self):
        action = {"skill": {"slot": 1, "targetActorId": 2}}
        failure = MobaRolloutStepError(self.case.id, 101, "scripted", 2, action,
                                       MobaTrainingRequestError("input_dispatch_failed", "targetMissing"))
        with self.assertRaisesRegex(RuntimeError, "1 interrupted and 1 completed"):
            self.sample((failure, {"seed": 202, "reward": 0.25}))
        rejected, complete = self.attempts()
        self.assertEqual((rejected["scenarioId"], rejected["seed"], rejected["policy"]), (self.case.id, 101, "scripted"))
        self.assertEqual((rejected["code"], rejected["attemptedFrame"], rejected["action"]),
                         ("input_dispatch_failed", 2, action))
        self.assertNotIn("reward", rejected)
        self.assertEqual(complete, {"status": "completed", "seed": 202, "reward": 0.25})

    def test_transport_error_does_not_continue_on_an_untrusted_pipe(self):
        failure = MobaRolloutStepError(self.case.id, 101, "scripted", 2, {}, RuntimeError("pipe closed"))
        with self.assertRaisesRegex(RuntimeError, "pipe closed"):
            self.sample((failure,))
        self.assertEqual([row["status"] for row in self.attempts()], ["failed"])

    def test_complete_split_preserves_scoring_rows(self):
        rows = [{"seed": seed, "reward": 0.25} for seed in (101, 202)]
        self.assertEqual(self.sample(rows), rows)
        self.assertEqual(self.attempts(), [{**row, "status": "completed"} for row in rows])
