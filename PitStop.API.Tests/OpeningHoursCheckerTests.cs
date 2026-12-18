using PitStop.API.Models;
using PitStop.API.Services;
using Xunit;

namespace PitStop.API.Tests
{
    public class OpeningHoursCheckerTests
    {
        // 2026-12-18 is a Friday.
        private static readonly DateTime Friday = new DateTime(2026, 12, 18);
        private static readonly DateTime Saturday = Friday.AddDays(1);

        private static Washroom CreateWashroom(params WashroomOperatingHour[] hours)
        {
            return new Washroom
            {
                Name = "Test washroom",
                Source = "Test",
                Status = FacilityStatus.Unknown,
                OperatingHours = hours.ToList()
            };
        }

        private static WashroomOperatingHour Hours(DayOfWeek day, TimeOnly open, TimeOnly close)
        {
            return new WashroomOperatingHour { DayOfWeek = day, OpenTime = open, CloseTime = close };
        }

        private static WashroomOperatingHour Closed(DayOfWeek day)
        {
            return new WashroomOperatingHour { DayOfWeek = day, IsClosed = true };
        }

        // Open Friday 10 PM to 2 AM, closed on Thursday and Saturday.
        private static Washroom FridayNightOnly()
        {
            return CreateWashroom(
                Closed(DayOfWeek.Thursday),
                Hours(DayOfWeek.Friday, new TimeOnly(22, 0), new TimeOnly(2, 0)),
                Closed(DayOfWeek.Saturday));
        }

        // ---------- Overnight hours ----------

        [Fact]
        public void IsOpen_EarlyFridayBeforeOvernightShiftStarts_ReturnsFalse()
        {
            // Bug this protects: 1 AM Friday used to match Friday's own 2 AM closing time.
            Assert.False(OpeningHoursChecker.IsOpen(FridayNightOnly(), Friday.AddHours(1)));
        }

        [Fact]
        public void IsOpen_EarlySaturdayDuringFridaysOvernightHours_ReturnsTrue()
        {
            // Bug this protects: only Saturday's row was checked, so this showed as closed.
            Assert.True(OpeningHoursChecker.IsOpen(FridayNightOnly(), Saturday.AddHours(1)));
        }

        [Theory]
        [InlineData(21, 59, false)]
        [InlineData(22, 0, true)]
        [InlineData(23, 59, true)]
        [InlineData(24, 0, true)]
        [InlineData(25, 59, true)]
        [InlineData(26, 0, false)]
        public void IsOpen_OvernightBoundaries(int hoursAfterFridayStarts, int minutes, bool expected)
        {
            DateTime now = Friday.AddHours(hoursAfterFridayStarts).AddMinutes(minutes);

            Assert.Equal(expected, OpeningHoursChecker.IsOpen(FridayNightOnly(), now));
        }

        [Fact]
        public void GetHoursText_DuringYesterdaysOvernightHours_ShowsYesterdaysClosingTime()
        {
            var washroom = CreateWashroom(
                Hours(DayOfWeek.Friday, new TimeOnly(22, 0), new TimeOnly(2, 0)),
                Hours(DayOfWeek.Saturday, new TimeOnly(10, 0), new TimeOnly(18, 0)));

            string result = OpeningHoursChecker.GetHoursText(washroom, Saturday.AddHours(1));

            Assert.Equal($"Open until {new TimeOnly(2, 0).ToString("h:mm tt")}", result);
        }

        [Theory]
        [InlineData(4, false)]
        [InlineData(12, true)]
        [InlineData(23, true)]
        [InlineData(24, false)]
        public void IsOpen_ClosesAtMidnight(int hoursAfterFridayStarts, bool expected)
        {
            var washroom = CreateWashroom(
                Hours(DayOfWeek.Friday, new TimeOnly(5, 0), new TimeOnly(0, 0)),
                Closed(DayOfWeek.Saturday));

            Assert.Equal(expected, OpeningHoursChecker.IsOpen(washroom, Friday.AddHours(hoursAfterFridayStarts)));
        }

        // ---------- Other cases ----------

        [Theory]
        [InlineData(8, false)]
        [InlineData(9, true)]
        [InlineData(17, false)]
        public void IsOpen_NormalDaytimeHours(int hour, bool expected)
        {
            var washroom = CreateWashroom(
                Hours(DayOfWeek.Friday, new TimeOnly(9, 0), new TimeOnly(17, 0)));

            Assert.Equal(expected, OpeningHoursChecker.IsOpen(washroom, Friday.AddHours(hour)));
        }

        [Fact]
        public void IsOpen_StatusClosed_ReturnsFalseEvenDuringOpeningHours()
        {
            var washroom = CreateWashroom(
                Hours(DayOfWeek.Friday, new TimeOnly(9, 0), new TimeOnly(17, 0)));
            washroom.Status = FacilityStatus.Closed;

            Assert.False(OpeningHoursChecker.IsOpen(washroom, Friday.AddHours(12)));
        }

        [Fact]
        public void NoHoursSaved_IsShownWithUnknownHours()
        {
            var washroom = CreateWashroom();

            Assert.True(OpeningHoursChecker.IsOpen(washroom, Friday.AddHours(12)));
            Assert.Equal(
                "Hours unknown. Check before travelling.",
                OpeningHoursChecker.GetHoursText(washroom, Friday.AddHours(12)));
        }

        [Fact]
        public void GetHoursText_DatabasePrecisionLoss_StillShowsOpen24Hours()
        {
            // Bug this protects: PostgreSQL keeps 6 decimals, so TimeOnly.MaxValue changes when saved.
            var savedMaxValue = new TimeOnly(TimeOnly.MaxValue.Ticks / 10 * 10);
            var washroom = CreateWashroom(
                Hours(DayOfWeek.Friday, TimeOnly.MinValue, savedMaxValue));

            Assert.Equal("Open 24 hours", OpeningHoursChecker.GetHoursText(washroom, Friday.AddHours(12)));
        }
    }
}
