using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario.Tests
{
    /// <summary>
    /// 验证英雄展示复用预设库，连续播放与直接跳章都重新加载独立的表现舞台。
    /// </summary>
    public sealed class MobaHeroShowcaseTests
    {
        /// <summary>
        /// 验证正式清单引用七个英雄的六个章节，并保留普通分支的排查入口。
        /// </summary>
        [Test]
        public void CatalogListsSevenHeroesAndKeepsSkillVariants()
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var entries = window.GetVisibleEntries();
                var heroes = MobaHeroShowcaseCatalog.Load(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(), entries, out var error);
                Assert.That(error, Is.Null);
                Assert.That(heroes.Select(hero => hero.Id), Is.EquivalentTo(new[] { "annie", "gragas", "jhin", "jinx", "karthus", "lux", "veigar" }));
                foreach (var hero in heroes)
                    Assert.That(hero.Chapters.Select(chapter => chapter.Label), Is.EqualTo(new[] { "普攻", "被动", "Q", "W", "E", "R" }));
                var luxE = heroes.Single(hero => hero.Id == "lux").Chapters.Single(chapter => chapter.Label == "E");
                Assert.That(luxE.Main.CaseId, Is.EqualTo("lux-e"));
                Assert.That(luxE.Variants.Select(entry => entry.CaseId), Does.Contain("lux-e-queued-detonation")
                    .And.Contain("lux-e-owner-death-deployed"));
                var jhinR = heroes.Single(hero => hero.Id == "jhin").Chapters.Single(chapter => chapter.Label == "R");
                Assert.That(jhinR.Variants.Select(entry => entry.CaseId), Does.Contain("jhin-r-angled-shots")
                    .And.Contain("jhin-r-partial-expiry").And.Contain("jhin-r-frame-aiming"));
                Assert.That(MobaHeroShowcaseCatalog.Load(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(),
                    entries.Where(entry => entry.CaseId != "lux-e").ToArray(), out error), Is.Empty);
                Assert.That(error, Does.Contain("lux-e"));
            }
            finally { Object.DestroyImmediate(window); }
        }

        /// <summary>
        /// 验证每个英雄都能从普攻自动串到终极技能，结束后停留在最后一章。
        /// </summary>
        [TestCase("annie")]
        [TestCase("gragas")]
        [TestCase("jhin")]
        [TestCase("jinx")]
        [TestCase("karthus")]
        [TestCase("lux")]
        [TestCase("veigar")]
        public void ShowcasePlaysAllSixChaptersAndStopsAtTheEnd(string heroId)
        {
            var window = ScriptableObject.CreateInstance<MobaSkillPreviewWindow>();
            try
            {
                window.RefreshLibrary();
                var heroes = MobaHeroShowcaseCatalog.Load(MobaBattleScenarioRunner.DefaultArchivePresetDirectory(),
                    window.GetVisibleEntries(), out var error);
                Assert.That(error, Is.Null);
                var hero = heroes.Single(item => item.Id == heroId);
                window.StartShowcase(heroId);
                foreach (var chapter in hero.Chapters)
                {
                    Assert.That(window.SelectedPreviewPath, Is.EqualTo(Path.GetFullPath(chapter.Main.Path)));
                    Assert.That(window.LoadPendingPreview(), Is.True, chapter.Main.CaseId);
                    Assert.That(window.PlaybackCursor, Is.Zero);
                    var preview = window.GetPreview(window.SelectedPreviewPath);
                    Assert.That(preview.Rollback, Is.Null);
                    Assert.That(preview.InputRejections, Is.Empty, $"{chapter.Main.CaseId}: {string.Join("; ", preview.InputRejections)}");
                    window.AdvancePlayback(preview.Timeline.Frames.Count);
                }
                Assert.That(window.LoadPendingPreview(), Is.False);
                Assert.That(window.SelectedPreviewPath, Is.EqualTo(Path.GetFullPath(hero.Chapters.Last().Main.Path)));
                window.SelectShowcaseChapter(2, autoplay: false);
                Assert.That(window.LoadPendingPreview(), Is.True);
                window.AdvancePlayback(int.MaxValue);
                Assert.That(window.PlaybackCursor, Is.Zero);
                Assert.That(window.LoadPendingPreview(), Is.False);
                Assert.That(window.SelectedPreviewPath, Is.EqualTo(Path.GetFullPath(hero.Chapters[2].Main.Path)));
            }
            finally { Object.DestroyImmediate(window); }
        }
    }
}
