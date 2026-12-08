using HotelBooking.Payments;
using HotelBooking.Payments.Internal;

namespace HotelBooking.Tests;

public class InMemoryCardCompanyTests
{
    [Fact]
    public void Repeated_charge_request_does_not_take_money_twice()
    {
        var company = NewCompany();

        Assert.Equal(ChargeStatus.Charged, company.Charge("c-R101", "R101", "maya@example.com", 240m));
        Assert.Equal(ChargeStatus.Charged, company.Charge("c-R101", "R101", "maya@example.com", 240m));
        Assert.Equal(260m, company.Balance("maya@example.com"));
    }

    [Fact]
    public void Refund_is_idempotent_and_a_closed_card_leaves_the_saga_unresolved()
    {
        var company = NewCompany();
        company.Charge("c-R101", "R101", "maya@example.com", 240m);
        company.Close("maya@example.com");

        Assert.Equal(
            RefundStatus.Refused,
            company.Refund("r-R101", "c-R101", "R101", "maya@example.com", 240m));
        Assert.Equal(RefundStatus.Refused, company.Refund("r-R101", "c-R101", "R101", "maya@example.com", 240m));
        Assert.Equal(260m, company.Balance("maya@example.com"));
    }

    [Fact]
    public void Refund_before_a_late_charge_voids_that_charge_request()
    {
        var company = NewCompany();

        Assert.Equal(
            RefundStatus.Refunded,
            company.Refund("r-R101", "c-R101", "R101", "maya@example.com", 240m));
        Assert.Equal(ChargeStatus.Declined, company.Charge("c-R101", "R101", "maya@example.com", 240m));
        Assert.Equal(500m, company.Balance("maya@example.com"));
    }

    private static InMemoryCardCompany NewCompany() =>
        new(new Dictionary<string, decimal> { ["maya@example.com"] = 500m });
}
