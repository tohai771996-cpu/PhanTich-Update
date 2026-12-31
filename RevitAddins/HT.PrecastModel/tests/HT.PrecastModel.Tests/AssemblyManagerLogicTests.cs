using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HT.PrecastModel.Core.AssemblyManager;
using Xunit;

namespace HT.PrecastModel.Tests
{
    public class AssemblyManagerLogicTests
    {
        [Theory]
        [InlineData("A2", "A10", -1)]
        [InlineData("GFP002", "GFP010", -1)]
        [InlineData("PW-10", "PW-2", 1)]
        [InlineData("L1P001", "L1P001", 0)]
        public void NaturalSort_OrdersNumbersHumanStyle(string a, string b, int expectedSign)
        {
            int actual = Math.Sign(DrawingRegisterLogic.CompareNatural(a, b));
            Assert.Equal(expectedSign, actual);
        }

        [Theory]
        [InlineData("P001", "PRECAST MARKING PLAN", false, "", 0, "")]
        [InlineData("B1P01", "BASEMENT WALL", true, "", 1, "BASEMENT")]
        [InlineData("GFP005", "PANEL GF", true, "", 2, "GROUND FLOOR")]
        [InlineData("TL4-CP010", "PANEL", true, "", 6, "LEVEL 4")]
        [InlineData("201", "WALL PANEL", true, "", 4, "LEVEL 2")]
        [InlineData("RFP01", "ROOF PARAPET", true, "", 100, "ROOF")]
        [InlineData("XX99", "MISC DETAIL", true, "", 101, "OTHER SHEETS")]
        public void DetermineSheetGroup_ClassifiesFloorsAccurately(
            string num, string name, bool isAsm, string loc, int expectedOrder, string expectedGroup)
        {
            var (order, title) = DrawingRegisterLogic.DetermineSheetGroup(num, name, isAsm, loc);
            Assert.Equal(expectedOrder, order);
            Assert.Equal(expectedGroup, title);
        }

        [Theory]
        [InlineData("30.09.26", true, 2026, 9, 30)]
        [InlineData("7/10/2026", true, 2026, 10, 7)]
        [InlineData("15-01-25", true, 2025, 1, 15)]
        [InlineData("TBD", false, 0, 0, 0)]
        public void ParseRevisionDate_HandlesMultipleFormats(
            string input, bool expectDate, int y, int m, int d)
        {
            var (isDate, dt, _) = DrawingRegisterLogic.ParseRevisionDate(input);
            Assert.Equal(expectDate, isDate);
            if (expectDate)
                Assert.Equal(new DateTime(y, m, d), dt);
        }

        [Theory]
        [InlineData(1, "A")]
        [InlineData(4, "D")]
        [InlineData(26, "Z")]
        [InlineData(27, "AA")]
        [InlineData(66, "BN")]
        public void GetColumnLetter_MatchesExcelColumns(int index, string expected)
        {
            Assert.Equal(expected, DrawingRegisterLogic.GetColumnLetter(index));
        }

        [Fact]
        public void SanitizeName_RemovesIllegalRevitChars()
        {
            Assert.Equal("PW_01_A", AssemblyManagerHelpers.SanitizeName(" PW:01*A "));
            Assert.Equal("Assembly", AssemblyManagerHelpers.SanitizeName("   "));
        }

        [Fact]
        public void FilterRegisterRows_SupportsMultiTokenAndSorting()
        {
            var rows = new List<DrawingRegisterRowItem>
            {
                DrawingRegisterRowItem.Create(1, "L1P010", "PANEL B", true, "L1P010", 3, "LEVEL 1", "IFC", "B",
                    new Dictionary<long, string> { { 100, "B" } }, "B (10.10.26)"),
                DrawingRegisterRowItem.Create(2, "L1P002", "PANEL A", true, "L1P002", 3, "LEVEL 1", "IFA", "A",
                    new Dictionary<long, string> { { 99, "A" } }, "A (01.10.26)"),
                DrawingRegisterRowItem.Create(3, "P001", "MARKING PLAN", false, "", 0, "", "IFC", "B",
                    new Dictionary<long, string> { { 100, "B" } }, "B (10.10.26)")
            };

            List<DrawingRegisterRowItem> allSorted = DrawingRegisterLogic.FilterRegisterRows(rows, sortAssemblyByName: true);
            Assert.Equal(new long[] { 3, 2, 1 }, allSorted.Select(r => r.SheetId).ToArray());

            List<DrawingRegisterRowItem> onlyIfcAsm = DrawingRegisterLogic.FilterRegisterRows(
                rows, kindFilter: "assembly", issueFilter: "IFC", revIdFilter: 100, query: "l1p panel");
            Assert.Single(onlyIfcAsm);
            Assert.Equal(1, onlyIfcAsm[0].SheetId);
        }

        [Fact]
        public void CloudAuditRow_DetectsManualNoCloudAndMultiRev()
        {
            var clouds = new List<CloudItemInfo>
            {
                new CloudItemInfo { CloudId = 10, RevId = 1, RevSeq = 1, RevShortLabel = "Rev A [Seq 01]", OwnerViewId = 50, OwnerViewLabel = "PLAN" },
                new CloudItemInfo { CloudId = 11, RevId = 2, RevSeq = 2, RevShortLabel = "Rev B [Seq 02]", OwnerViewId = 50, OwnerViewLabel = "PLAN" }
            };
            var manual = new List<ProjectRevisionInfo>
            {
                new ProjectRevisionInfo { Id = 3, SequenceNumber = 3, ShortLabel = "Rev C [Seq 03]" }
            };

            CloudAuditRowItem row = CloudAuditRowItem.CreateSheetModeRow(
                200, "L1P001", "PANEL 1", "L1P001", clouds, manual);

            Assert.True(row.HasClouds);
            Assert.True(row.IsMultiRevCloud);
            Assert.True(row.HasManualNoCloud);
            Assert.StartsWith("Rev B [Seq 02] (1), Rev A [Seq 01] (1)", row.CloudRevisionsDisplay);
            Assert.Contains("Rev tick tay lẻ", row.AuditStatusText);
            Assert.True(row.MatchesRevId(3));
            Assert.Equal(new long[] { 11 }, row.GetTargetCloudIds(2));
        }

        [Fact]
        public void ExportDrawingRegisterCsv_WritesUtf8BomAndEscapedValues()
        {
            string tmp = Path.Combine(Path.GetTempPath(), $"ht_dr_test_{Guid.NewGuid():N}.csv");
            try
            {
                var revs = new List<ProjectRevisionInfo>
                {
                    new ProjectRevisionInfo { Id = 1, SequenceNumber = 1, RevisionDate = "01.10.26" }
                };
                var rows = new List<DrawingRegisterRowItem>
                {
                    DrawingRegisterRowItem.Create(1, "L1P001", "PANEL \"A\", TOP", true, "L1P001", 3, "LEVEL 1", "IFC", "1",
                        new Dictionary<long, string> { { 1, "1" } }, "1 (01.10.26)")
                };

                DrawingRegisterLogic.ExportDrawingRegisterCsv(rows, revs, tmp);
                byte[] bytes = File.ReadAllBytes(tmp);
                Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
                string text = File.ReadAllText(tmp);
                Assert.Contains("\"PANEL \"\"A\"\", TOP\"", text);
                Assert.Contains("Rev [Seq 01] (01.10.26)", text);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
    }
}
