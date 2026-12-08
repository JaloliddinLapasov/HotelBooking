using HotelBooking.Payments;
using HotelBooking.Payments.Internal;

namespace HotelBooking.Tests;

public class PaymentTests
{
    [Theory]
    [InlineData(120, PaymentStatus.Paid)]
    [InlineData(0, PaymentStatus.Declined)]
    [InlineData(-1, PaymentStatus.Declined)]
    public void Simulated_payment_uses_the_amount_to_choose_a_status(
        decimal amount,
        PaymentStatus expected)
    {
        var payments = new SimulatedPaymentService();

        Assert.Equal(expected, payments.TakeDeposit("R101", amount));
    }
}
