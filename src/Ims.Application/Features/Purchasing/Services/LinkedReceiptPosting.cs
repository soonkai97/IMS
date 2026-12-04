using Ims.Application.Features.Documents;
using Ims.Application.Features.Modules;
using Ims.Domain;
namespace Ims.Application.Features.Purchasing;

public sealed class LinkedReceiptPosting(IReadRepository<PurchaseOrder> orders, IPurchaseOrderReceiving receiving, IModuleSwitches modules, ITransactionLocker locker, ICurrentUser current,
    IClock clock, ICallerPermissions caller) : IDocumentLinkPosting, IAppService
{
    public DocumentLinkKind Kind => DocumentLinkKind.PurchaseOrder;

    public async Task<LinkedPostingState?> BeforePostAsync(StockDocument document, CancellationToken ct)
    {
        if (document.PurchaseOrderId is not { } key) return null;

        // First lock of the transaction: nothing has locked stock yet (the balance loader does it after this returns).
        await locker.LockPurchaseOrderAsync(key, ct);
        await LinkedReceiptGuard.EnsureAsync(DocumentActions.Post, caller, modules, ct);
        var order = await orders.FirstOrDefaultAsync(new PurchaseOrderForReceiptSpec(key), ct) ?? throw new NotFoundException(Messages.PurchaseOrderNotFound);
        // The order's number, status and figures are shown to readers of purchase orders only (as when the receipt was made), so anyone else is refused in general words.
        var mayRead = caller.Has(Permissions.PoRead);
        if (!order.CanBeReceived) throw new ConflictException(mayRead ? Messages.PurchaseOrderNotReceivable(order.No, order.Status) : Messages.ReceiptOrderNotOpen);

        var received = await receiving.ReceivedAsync(key, ct);
        var thisReceipt = document.Lines.Where(l => l.PurchaseOrderLineNo is not null).Select(l => new ReceiptQuantity(l.PurchaseOrderLineNo!.Value, l.Qty, l.BaseQty)).ToList();
        var over = order.OverReceipts(received, thisReceipt);
        if (over.Count > 0) throw mayRead ? OverReceiptFor(order, over) : new ConflictException(Messages.ReceiptOverRemaining);

        return new LinkedPosting(order, received, thisReceipt);
    }

    public void CloseOrder(LinkedPostingState? state, StockDocument document, DateTime postedAt)
    {
        if (state is not LinkedPosting { Order: var order, Received: var received, ThisReceipt: var thisReceipt }) return;
        // The order decides from what it was told under its lock whether this receipt brings in the last quantity, and raises the event its audit row comes from. As before, the close takes its own reading of the clock.
        order.CloseIfFullyReceived(received, thisReceipt, current.UserId, document.No, clock.UtcNow);
    }

    private static OverReceiptException OverReceiptFor(PurchaseOrder order, IReadOnlyList<OverReceipt> over)
    {
        var lines = over.Select(o => (Over: o, Line: order.Lines.First(l => l.LineNo == o.LineNo))).ToList();
        var message = string.Join(" ", lines.Select(x => Messages.ReceiptLineOverReceipt(x.Over, x.Line.Product.Sku, x.Line.Uom.Code)));
        return new OverReceiptException(message, lines.Select(x => new OverReceiptLine(x.Over.LineNo, x.Line.Product.Sku, x.Over.Ordered, x.Over.Received, x.Over.Remaining, x.Over.Requested)).ToList());
    }
}
