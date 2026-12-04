using Ims.Application.Features.Documents;
using Ims.Domain;
namespace Ims.Application.Features.Sales;

/// <summary>What posting a linked delivery carries from the checks under the order's lock to the close: the order, what the Posted deliveries took out (read under the lock) and what this delivery takes.</summary>
public sealed record SalesLinkedPosting(SalesOrder Order, IReadOnlyDictionary<int, DeliveredQuantity> Delivered, IReadOnlyCollection<DeliveryQuantity> ThisDelivery) : LinkedPostingState;
