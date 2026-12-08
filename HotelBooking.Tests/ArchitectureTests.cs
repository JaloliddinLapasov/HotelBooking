using HotelBooking.Reservations;
using NetArchTest.Rules;

namespace HotelBooking.Tests;

public class ArchitectureTests
{
    private static readonly System.Reflection.Assembly ApplicationAssembly = typeof(BookingService).Assembly;

    [Fact]
    public void Reservations_uses_only_public_module_contracts()
    {
        AssertModuleDoesNotDependOn("HotelBooking.Reservations", "HotelBooking.Rooms.Internal");
        AssertModuleDoesNotDependOn("HotelBooking.Reservations", "HotelBooking.Notifications.Internal");
        AssertModuleDoesNotDependOn("HotelBooking.Reservations", "HotelBooking.Payments.Internal");
    }

    [Fact]
    public void Notifications_does_not_depend_on_reservations()
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .That()
            .ResideInNamespaceStartingWith("HotelBooking.Notifications")
            .Should()
            .NotHaveDependencyOn("HotelBooking.Reservations")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Rooms_and_payments_do_not_depend_on_other_module_internals()
    {
        AssertModuleDoesNotDependOn("HotelBooking.Rooms", "HotelBooking.Reservations.Internal");
        AssertModuleDoesNotDependOn("HotelBooking.Rooms", "HotelBooking.Notifications.Internal");
        AssertModuleDoesNotDependOn("HotelBooking.Payments", "HotelBooking.Reservations.Internal");
        AssertModuleDoesNotDependOn("HotelBooking.Payments", "HotelBooking.Notifications.Internal");
    }

    private static void AssertModuleDoesNotDependOn(string moduleNamespace, string forbiddenNamespace)
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .That()
            .ResideInNamespaceStartingWith(moduleNamespace)
            .Should()
            .NotHaveDependencyOn(forbiddenNamespace)
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"{moduleNamespace} depends on {forbiddenNamespace}: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }
}
