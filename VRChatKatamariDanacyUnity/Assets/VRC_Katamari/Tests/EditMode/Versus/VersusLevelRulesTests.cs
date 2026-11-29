using System.Collections.Generic;
using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusLevelRulesTests
    {
        private static string Row(string table, int slot, float x, float y, float z, int dir, int size)
        {
            return table + "\t" + slot + "\t" + x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\t" + y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\t" + z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "\t" + dir + "\t" + size + "\tHASH";
        }

        private static string[] Table(string name, int slots)
        {
            List<string> lines = new List<string>();
            lines.Add("field\tslot\tposX\tposY\tposZ\ts32Dir\ts32Size_mm\thash16");
            lines.Add(Row("other", 0, 9f, 9f, 9f, 9, 9));
            for (int i = 0; i < slots; i++) lines.Add(Row(name, i, i * 10f, -i * 5f, i * 100f + 0.5f, i * 30 - 90, 1500));
            lines.Add("");
            return lines.ToArray();
        }

        [Test]
        public void CoreInitTableIsKnownForTheVs2Level()
        {
            Assert.That(VersusLevelRules.CoreInitTableFor("_ref_wlk_vs2"), Is.EqualTo("ssCoreInit_vs_2"));
            Assert.That(VersusLevelRules.CoreInitTableFor("_ref_vs00"), Is.Null);
            Assert.That(VersusLevelRules.CoreInitTableFor(null), Is.Null);
        }

        [TestCase("wlk_mono_2344", true, 2344)]
        [TestCase("wlk_mono_0031", true, 31)]
        [TestCase("wlk_mono_", false, -1)]
        [TestCase("wlk_mono_12a", false, -1)]
        [TestCase("wlk_mono_1234567", false, -1)]
        [TestCase("crab", false, -1)]
        [TestCase(null, false, -1)]
        public void MonoIdParsesOnlyWlkDefs(string def, bool ok, int id)
        {
            int parsed;
            Assert.That(VersusLevelRules.TryParseMonoId(def, out parsed), Is.EqualTo(ok));
            Assert.That(parsed, Is.EqualTo(id));
        }

        [Test]
        public void StoreGetsCollisionAndGrassPlatformLosesIt()
        {
            Assert.That(VersusLevelRules.ActionForDef("wlk_mono_2344"), Is.EqualTo(VersusLevelRules.ActionAddCollisionBox));
            Assert.That(VersusLevelRules.ActionForDef("wlk_mono_2460"), Is.EqualTo(VersusLevelRules.ActionRemoveCollision));
            Assert.That(VersusLevelRules.ActionForDef("wlk_mono_0393"), Is.EqualTo(VersusLevelRules.ActionNone));
            Assert.That(VersusLevelRules.ActionForDef("not a def"), Is.EqualTo(VersusLevelRules.ActionNone));
        }

        [Test]
        public void RoundIsThreeMinutes()
        {
            Assert.That(VersusLevelRules.RoundSeconds, Is.EqualTo(180f));
        }

        [Test]
        public void ParsesAllEightSlotsOfOneTable()
        {
            float[] pos = new float[24];
            int[] dir = new int[8];
            int[] size = new int[8];
            string error;
            Assert.That(VersusLevelRules.TryParseCoreInitTable(Table("ssCoreInit_vs_2", 8), "ssCoreInit_vs_2", pos, dir, size, out error), Is.True, error);
            Assert.That(pos[3], Is.EqualTo(10f));
            Assert.That(pos[4], Is.EqualTo(-5f));
            Assert.That(pos[5], Is.EqualTo(100.5f));
            Assert.That(dir[1], Is.EqualTo(-60));
            Assert.That(size[7], Is.EqualTo(1500));
        }

        [Test]
        public void RefusesAShortTable()
        {
            string error;
            Assert.That(VersusLevelRules.TryParseCoreInitTable(Table("ssCoreInit_vs_2", 7), "ssCoreInit_vs_2", new float[24], new int[8], new int[8], out error), Is.False);
            Assert.That(error, Does.Contain("7"));
        }

        [Test]
        public void RefusesAMissingTable()
        {
            string error;
            Assert.That(VersusLevelRules.TryParseCoreInitTable(Table("ssCoreInit_vs_2", 8), "ssCoreInit_vs_9", new float[24], new int[8], new int[8], out error), Is.False);
        }

        [Test]
        public void RefusesARepeatedSlot()
        {
            List<string> lines = new List<string>(Table("ssCoreInit_vs_2", 8));
            lines.Add(Row("ssCoreInit_vs_2", 3, 1f, 1f, 1f, 1, 1500));
            string error;
            Assert.That(VersusLevelRules.TryParseCoreInitTable(lines.ToArray(), "ssCoreInit_vs_2", new float[24], new int[8], new int[8], out error), Is.False);
            Assert.That(error, Does.Contain("twice"));
        }

        [Test]
        public void RefusesANonNumericRow()
        {
            string[] lines = { "ssCoreInit_vs_2\t0\tx\t1\t2\t3\t1500\tH" };
            string error;
            Assert.That(VersusLevelRules.TryParseCoreInitTable(lines, "ssCoreInit_vs_2", new float[24], new int[8], new int[8], out error), Is.False);
        }

        [Test]
        public void RefusesWrongSizedOutputArrays()
        {
            string error;
            Assert.That(VersusLevelRules.TryParseCoreInitTable(Table("ssCoreInit_vs_2", 8), "ssCoreInit_vs_2", new float[3], new int[8], new int[8], out error), Is.False);
        }
    }
}
