using System;
using System.IO;
using AbilityKit.Demo.Moba.BattleScenario;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.BattleScenario.Runner;

public static partial class Program
{
    private static int RecordMotionLab(string[] args)
    {
        if (args.Length != 3)
        {
            System.Console.Error.WriteLine("Usage: --motion-lab <case.battlescenario> <recording.json>");
            return 1;
        }

        try
        {
            var scenario = LoadScenario(args[1]);
            var recording = MobaBattleScenarioWorldRunner.RecordMotionLab(scenario);
            using var stream = File.CreateText(args[2]);
            using var writer = new JsonTextWriter(stream);
            JsonSerializer.CreateDefault().Serialize(writer, recording);
            System.Console.WriteLine(recording.Result.Summary);
            return recording.Result.Passed ? 0 : 3;
        }
        catch (Exception error)
        {
            System.Console.Error.WriteLine("位移实验室录制失败: " + error);
            return 2;
        }
    }
}
