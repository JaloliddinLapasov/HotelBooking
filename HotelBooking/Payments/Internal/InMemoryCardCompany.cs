using HotelBooking.Payments;

namespace HotelBooking.Payments.Internal;

public sealed class InMemoryCardCompany(
    IReadOnlyDictionary<string, decimal> balances,
    IEnumerable<string>? closedAccounts = null) : ICardCompany
{
    private readonly object _gate = new();
    private readonly Dictionary<string, decimal> _balances = new(balances, StringComparer.Ordinal);
    private readonly HashSet<string> _closed = new(closedAccounts ?? [], StringComparer.Ordinal);
    private readonly Dictionary<string, (string Kind, decimal Amount)> _charges = new(StringComparer.Ordinal);

    public ChargeStatus Charge(string requestId, string reservationId, string guestEmail, decimal amount)
    {
        lock (_gate)
        {
            if (_charges.TryGetValue(requestId, out var previous))
            {
                return previous.Kind == "charge" ? ChargeStatus.Charged : ChargeStatus.Declined;
            }

            if (!_balances.TryGetValue(guestEmail, out var balance) ||
                balance < amount ||
                _closed.Contains(guestEmail))
            {
                _charges.Add(requestId, ("declined", 0m));
                return ChargeStatus.Declined;
            }

            _balances[guestEmail] = balance - amount;
            _charges.Add(requestId, ("charge", amount));
            return ChargeStatus.Charged;
        }
    }

    public RefundStatus Refund(
        string requestId,
        string chargeRequest,
        string reservationId,
        string guestEmail,
        decimal amount)
    {
        lock (_gate)
        {
            if (!_charges.TryGetValue(chargeRequest, out var charged))
            {
                _charges[chargeRequest] = ("void", 0m);
                return RefundStatus.Refunded;
            }

            if (charged.Kind != "charge" || _charges.ContainsKey(requestId))
            {
                return RefundStatus.Refunded;
            }

            if (_closed.Contains(guestEmail))
            {
                return RefundStatus.Refused;
            }

            _balances[guestEmail] = _balances.GetValueOrDefault(guestEmail) + amount;
            _charges[requestId] = ("refund", amount);
            return RefundStatus.Refunded;
        }
    }

    public void Close(string guestEmail)
    {
        lock (_gate)
        {
            _closed.Add(guestEmail);
        }
    }

    public decimal Balance(string guestEmail)
    {
        lock (_gate)
        {
            return _balances.GetValueOrDefault(guestEmail);
        }
    }
}
