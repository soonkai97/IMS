using Ims.Application.Features.Documents;
using Ims.Domain;
namespace Ims.Application.Features.Purchasing;

/// <summary>What posting a linked receipt carries from the checks under the order's lock to the close: the order, what the Posted receipts brought in (read under the lock) and what this receipt brings.</summary>
public sealed record LinkedPosting(PurchaseOrder Order, IReadOnlyDictionary<int, ReceivedQuantity> Received, IReadOnlyCollection<ReceiptQuantity> ThisReceipt) : LinkedPostingState;
