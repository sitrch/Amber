using System.Collections.Generic;
using Xunit;
using LinearCut.Controls;

namespace LinearCut.Tests
{
    public class SubtractManualPartsTests
    {
        [Fact]
        public void AllMatch_SameLength_RemovesAll()
        {
            var manual = new List<double> { 100, 100, 100, 100 };
            int remaining = ExportControl.SubtractManualParts(100, 4, manual);
            Assert.Equal(0, remaining);
            Assert.Empty(manual);
        }

        [Fact]
        public void PartialMatch_RemovesOnlyMatched()
        {
            var manual = new List<double> { 100, 100 };
            int remaining = ExportControl.SubtractManualParts(100, 4, manual);
            Assert.Equal(2, remaining);
            Assert.Empty(manual);
        }

        [Fact]
        public void NoMatch_ReturnsFullQty()
        {
            var manual = new List<double> { 200, 300 };
            int remaining = ExportControl.SubtractManualParts(100, 4, manual);
            Assert.Equal(4, remaining);
            Assert.Equal(2, manual.Count);
        }

        [Fact]
        public void MoreManualThanQty_RemovesQtyLeavesExcess()
        {
            var manual = new List<double> { 100, 100, 100, 100, 100 };
            int remaining = ExportControl.SubtractManualParts(100, 2, manual);
            Assert.Equal(0, remaining);
            Assert.Equal(3, manual.Count);
        }

        [Fact]
        public void MixedLengths_RemovesOnlyMatchingLength()
        {
            var manual = new List<double> { 100, 200, 100, 300, 100 };
            int remaining = ExportControl.SubtractManualParts(100, 4, manual);
            Assert.Equal(1, remaining);
            Assert.Equal(2, manual.Count);
            Assert.DoesNotContain(100.0, manual);
        }

        [Fact]
        public void QtySix_AllManual_RemovesAll()
        {
            var manual = new List<double> { 500, 500, 500, 500, 500, 500 };
            int remaining = ExportControl.SubtractManualParts(500, 6, manual);
            Assert.Equal(0, remaining);
            Assert.Empty(manual);
        }

        [Fact]
        public void EmptyManualList_ReturnsFullQty()
        {
            var manual = new List<double>();
            int remaining = ExportControl.SubtractManualParts(100, 3, manual);
            Assert.Equal(3, remaining);
        }
    }
}
