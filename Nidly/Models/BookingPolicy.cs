namespace Nidly.Models
{
    public static class BookingPolicy
    {
        private static readonly TimeZoneInfo IndiaTimeZone =
            TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");

        public const decimal TicketPriceInr = 5m;
        public const string NewYearCouponCode = "NEWYEAR2027";
        public const decimal NewYearDiscountPercent = 27m;
        public const string FreeCouponCode = "NEWYEAR1";
        public const decimal FreeCouponDiscountPercent = 100m;
        public const int SeatHoldMinutes = 15;
        public static readonly DateOnly NewYearValidThrough = new(2027, 1, 31);

        public static DateOnly TodayInIndia =>
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, IndiaTimeZone));
    }
}
