namespace Modules.Orders.Domain.Orders.Models
{
    public enum OrderCreationSagaStep
    {
        None,
        PendentToStart,
        ReservingStock,
        InitiatingCheckout,
        Completed,
        Compensating,
        Compensated,
        Failed
    }
}