namespace Ims.Domain;

/// <summary>
/// A receipt or issue and its Figure 5 state machine: Draft -> Submitted -> (Approved) -> Posted -> Reversed, or Cancelled; a Submitted
/// document can also be recalled to Draft by its submitter. Posting is the irreversible step: a posted document is never edited, only reversed.
/// All state changes go through the methods below, so an illegal transition cannot happen.
/// </summary>
/// <remarks>
/// An aggregate root (<see cref="AggregateRoot"/>, DDD-16): every change that the audit trail records as a workflow row raises one event once the change is made, carrying what the audit row prints
/// (<c>Stock/Events</c>); a refused change raises nothing. <c>StockDocumentAuditSubscriber</c> writes the rows. Create, submit, approve, reject, recall, cancel, post (<see cref="MarkPosted"/>) and reverse
/// (<see cref="MarkReversed"/>) raise events. The create is several calls (the factory, <see cref="AssignNumber"/>, <see cref="AddLines"/>) and one audit row, so it is one event, raised by
/// the call that brings the first lines.
/// </remarks>
public sealed class StockDocument : AggregateRoot
{
    private StockDocument() { }

    public DocumentType Type { get; private set; }
    public string No { get; private set; } = "";
    public DocumentStatus Status { get; private set; } = DocumentStatus.Draft;
    public int WarehouseId { get; private set; }
    public int? PartnerId { get; private set; }
    public IssuePurpose? Purpose { get; private set; }
    public string? Remark { get; private set; }

    public int CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public int? SubmittedBy { get; private set; }
    public DateTime? SubmittedAt { get; private set; }
    public int? ApprovedBy { get; private set; }
    public DateTime? ApprovedAt { get; private set; }
    public int? PostedBy { get; private set; }
    public DateTime? PostedAt { get; private set; }

    /// <summary>Set at submit time from the approval rules; false means a submitted document may be posted directly.</summary>
    public bool RequiresApproval { get; private set; }

    /// <summary>Set at submit time: an approval rule that only a role above Supervisor (for example the Owner) may satisfy fired.</summary>
    public bool IsLarge { get; private set; }

    /// <summary>Set at submit time: an issue was submitted although stock is short (negative stock is allowed), so the approver must give an override reason when approving.</summary>
    public bool RequiresOverride { get; private set; }

    public string? RejectionReason { get; private set; }

    /// <summary>Who returned the document to Draft and when. Cleared when it is submitted again.</summary>
    public int? RejectedBy { get; private set; }
    public DateTime? RejectedAt { get; private set; }

    /// <summary>A Draft that a reviewer sent back: the creator sees it as "Returned" until it is submitted again.</summary>
    public bool IsReturned => Status == DocumentStatus.Draft && RejectionReason is not null;
    public string? CancelReason { get; private set; }
    public string? ReversalReason { get; private set; }

    /// <summary>When the document was reversed (UTC). The movements report dates the reversal row with it.</summary>
    public DateTime? ReversedAt { get; private set; }

    /// <summary>Who reversed the document; null until it is reversed. (Documents reversed before this was recorded were filled in from their reversal ledger entries.)</summary>
    public int? ReversedBy { get; private set; }
    public int? ReversesDocumentId { get; private set; }

    /// <summary>
    /// The purchase order this receipt was created from (module purchasing); null for every other document. Set once, when the receipt is created from an Approved order
    /// (<see cref="CreateFromPurchaseOrder"/>), and never changed: no method assigns it again. Its lines then name the order's lines by <see cref="StockDocumentLine.PurchaseOrderLineNo"/>.
    /// </summary>
    public int? PurchaseOrderId { get; private set; }

    /// <summary>
    /// The sales order this delivery was created from (module sales); null for every other document. Set once, when the delivery is created from an Approved order (<see cref="CreateFromSalesOrder"/>),
    /// and never changed: no method assigns it again. A document carries at most one link (<see cref="PurchaseOrderId"/> or this), because each is set only by its own factory on a document that has none.
    /// Its lines then name the order's lines by <see cref="StockDocumentLine.SalesOrderLineNo"/>.
    /// </summary>
    public int? SalesOrderId { get; private set; }

    /// <summary>
    /// The document this one returns (module returns): a customer return is a Receipt of the goods of a Posted sale issue, a supplier return an Issue of the goods of a Posted receipt. Null for every other
    /// document. Set once, when the return is created (<see cref="CreateReturn"/>), and never changed. A document carries at most one link, and a return is never itself returned. Its lines then name the
    /// original's lines by <see cref="StockDocumentLine.ReturnOfLineNo"/>, a position 1 to n over the original's lines in key order (<see cref="DocumentLinePositions"/>).
    /// </summary>
    public int? ReturnOfDocumentId { get; private set; }

    /// <summary>Why the approver allowed stock to go below zero. Entered when approving (BR-03), required when <see cref="RequiresOverride"/> is set, and read by the posting run.</summary>
    public string? NegativeStockOverrideReason { get; private set; }

    private readonly List<StockDocumentLine> _lines = [];

    /// <summary>The number of the order or document this one was created from, kept until <see cref="AddLines"/> completes the create and raises <see cref="StockDocumentCreated"/> with it (the audit row of a create names it). Not a column.</summary>
    private string? _linkedNo;

    /// <summary>Read-only view: lines change only through <see cref="AddLines"/> and <see cref="ReplaceLines"/>, and only while the document is a Draft.</summary>
    public IReadOnlyList<StockDocumentLine> Lines => _lines;

    // Navigation properties used by read-side projections.
    public Warehouse Warehouse { get; private set; } = null!;
    public Partner? Partner { get; private set; }
    public User CreatedByUser { get; private set; } = null!;
    public User? SubmittedByUser { get; private set; }
    public User? ApprovedByUser { get; private set; }
    public User? PostedByUser { get; private set; }
    public User? RejectedByUser { get; private set; }
    public User? ReversedByUser { get; private set; }
    public PurchaseOrder? PurchaseOrder { get; private set; }
    public SalesOrder? SalesOrder { get; private set; }
    public StockDocument? ReturnOf { get; private set; }

    private readonly List<StockDocument> _returns = [];

    /// <summary>The documents created to return this one (the other side of <see cref="ReturnOf"/>). Never loaded to be changed: it exists so the document query can ask whether a Posted return exists in the same statement.</summary>
    public IReadOnlyCollection<StockDocument> Returns => _returns;

    /// <summary>The order this document was created from, if any: its kind and key. At most one (see <see cref="SalesOrderId"/>).</summary>
    /// <exception cref="InvalidOperationException">Both keys are set: no code path does that, so the stored row is corrupt and nothing should act on it.</exception>
    public DocumentLink Link =>
        (PurchaseOrderId is null ? 0 : 1) + (SalesOrderId is null ? 0 : 1) + (ReturnOfDocumentId is null ? 0 : 1) > 1 ? throw new InvalidOperationException($"Document {No} carries more than one link.")
        : PurchaseOrderId is { } purchase ? new DocumentLink(DocumentLinkKind.PurchaseOrder, purchase)
        : SalesOrderId is { } sales ? new DocumentLink(DocumentLinkKind.SalesOrder, sales)
        : ReturnOfDocumentId is { } original ? new DocumentLink(DocumentLinkKind.Return, original)
        : DocumentLink.None;

    /// <summary>True for a customer return or a supplier return (see <see cref="ReturnOfDocumentId"/>). Not to be confused with <see cref="IsReturned"/>, a Draft a reviewer sent back.</summary>
    public bool IsReturn => ReturnOfDocumentId is not null;

    /// <summary>
    /// True for a Posted receipt, or a Posted issue for a sale, that is not itself a return: the goods can come back (or go back out) against it. An issue for use or scrap, a return, and a document
    /// that is not Posted (Draft, Submitted, Approved, Reversed, Cancelled) cannot. What <see cref="CreateReturn"/> accepts, and what a reversal asks before it looks for the returns of this document.
    /// </summary>
    public bool CanBeReturned => Status == DocumentStatus.Posted && !IsReturn && IsOfAReturnableKind;

    /// <summary>A receipt (it goes back to its supplier) or an issue for a sale (it comes back from its customer); an issue for use or scrap has nothing to give back.</summary>
    private bool IsOfAReturnableKind => Type == DocumentType.Receipt || Purpose == IssuePurpose.Sale;

    /// <summary>
    /// BR-07 for a stock document: the person who submitted it may review it (approve or reject) only when the customer allows self-approval, and never when it is a return, whatever the setting says.
    /// </summary>
    /// <param name="allowSelfApproval">The setting as it is stored.</param>
    public bool AllowsSelfReview(bool allowSelfApproval) => allowSelfApproval && !IsReturn;

    /// <summary>True for a receipt created from a purchase order or a delivery created from a sales order: its lines must name the order's lines, and its partner and warehouse are the order's.</summary>
    public bool IsLinked => Link.IsLinked;

    public decimal TotalQty => Lines.Sum(l => l.BaseQty);
    [VisibleWith(Permissions.CostView)]
    public decimal TotalAmount => Lines.Sum(l => l.Amount);

    public bool CanPost => Status == DocumentStatus.Approved ||
                           (Status == DocumentStatus.Submitted && !RequiresApproval);

    /// <summary>The facts <see cref="DocumentActionPolicy"/> needs to say what a user may do with this document.</summary>
    public DocumentActionContext ActionContext => new(Status, RequiresApproval, IsLarge, CreatedBy, SubmittedBy);

    /// <summary>Whose it is to take back: the one rule of <see cref="DocumentOwnership"/>, given who last changed the row.</summary>
    public DocumentOwnership Ownership => new(CreatedBy, SubmittedBy, RecRevisor, Status == DocumentStatus.Draft);

    /// <summary>Opens a new Draft. The number is assigned separately because allocation needs the database (BR-11).</summary>
    public static StockDocument Create(DocumentType type, Warehouse warehouse, Partner? partner, IssuePurpose? purpose,
        string? remark, int createdBy, DateTime now)
    {
        if (type is not (DocumentType.Receipt or DocumentType.Issue)) throw new DomainException(Messages.OnlyReceiptAndIssue);
        warehouse.EnsureUsable();
        partner?.EnsureUsableFor(type);
        if (purpose == IssuePurpose.Return) throw new DomainException(Messages.PurposeReturnReserved); // only a return created from a document has it

        return new StockDocument
        {
            Type = type,
            Warehouse = warehouse,
            WarehouseId = warehouse.Id,
            Partner = partner,
            PartnerId = partner?.Id,
            Purpose = type == DocumentType.Issue ? purpose ?? throw new DomainException(Messages.PurposeRequired) : null,
            Remark = remark,
            CreatedBy = createdBy,
            CreatedAt = now
        };
    }

    /// <summary>Opens a receipt Draft against an Approved purchase order (its warehouse and supplier, which must be loaded with it) and the link that is never changed afterwards. The lines are added separately.</summary>
    public static StockDocument CreateFromPurchaseOrder(PurchaseOrder order, int createdBy, DateTime now)
    {
        if (!order.CanBeReceived) throw new DomainException(Messages.PurchaseOrderNotReceivable(order.No, order.Status));
        var receipt = Create(DocumentType.Receipt, order.Warehouse, order.Supplier, purpose: null, remark: null, createdBy, now); // the order's own, loaded with it: they cannot be another warehouse or supplier
        receipt.PurchaseOrderId = order.Id;
        receipt._linkedNo = order.No;
        return receipt;
    }

    /// <summary>Opens an Issue Draft with purpose Sale against an Approved sales order (its warehouse and customer, which must be loaded with it) and the link that is never changed afterwards. The lines are added separately.</summary>
    public static StockDocument CreateFromSalesOrder(SalesOrder order, int createdBy, DateTime now)
    {
        if (!order.CanBeDelivered) throw new DomainException(Messages.SalesOrderNotDeliverable(order.No, order.Status));
        var delivery = Create(DocumentType.Issue, order.Warehouse, order.Customer, IssuePurpose.Sale, remark: null, createdBy, now); // the order's own, loaded with it: they cannot be another warehouse or customer
        delivery.SalesOrderId = order.Id;
        delivery._linkedNo = order.No;
        return delivery;
    }

    /// <summary>
    /// Opens the Draft return of a Posted document: a customer return (a Receipt, partner the customer) of a Posted Issue with purpose Sale, or a supplier return (an Issue with purpose Return, partner the
    /// supplier) of a Posted Receipt. The warehouse and the partner are the original's and never change; the original must be Posted (not Cancelled, not Reversed) and not itself a return. The lines are added
    /// separately, naming the original's lines. The partner is the original's whatever its type: <see cref="Partner.EnsureUsableFor"/> would refuse a customer on a Receipt, so it is not asked.
    /// </summary>
    public static StockDocument CreateReturn(StockDocument original, int createdBy, DateTime now)
    {
        if (original.Status != DocumentStatus.Posted) throw new DomainException(Messages.ReturnOriginalNotPosted(original.No, original.Status));
        if (original.IsReturn) throw new DomainException(Messages.ReturnOfAReturn(original.No));
        if (!original.IsOfAReturnableKind) throw new DomainException(Messages.ReturnOriginalNotReturnable(original.No));
        var customerReturn = original.Type == DocumentType.Issue; // a returnable issue is an issue for a sale
        original.Warehouse.EnsureUsable();

        return new StockDocument
        {
            Type = customerReturn ? DocumentType.Receipt : DocumentType.Issue,
            Warehouse = original.Warehouse,
            WarehouseId = original.WarehouseId,
            Partner = original.Partner,
            PartnerId = original.PartnerId,
            Purpose = customerReturn ? null : IssuePurpose.Return,
            CreatedBy = createdBy,
            CreatedAt = now,
            ReturnOfDocumentId = original.Id,
            _linkedNo = original.No
        };
    }

    /// <summary>The number is allocated once (BR-11) and never changes afterwards. A number that is not assigned (the default) assigns nothing. The column stays a <c>string</c> (SQL searches it), so the text is what is kept.</summary>
    public void AssignNumber(DocumentNumber number)
    {
        if (No.Length > 0) throw new DomainException(Messages.NumberAlreadyAssigned(No));
        No = number.Value;
    }

    public void UpdateHeader(Partner? partner, IssuePurpose? purpose, string? remark)
    {
        EnsureEditable();
        // A return keeps the original's partner (a customer on a receipt, a supplier on an issue, which EnsureUsableFor would refuse) and its purpose: nothing in a save can change them.
        if (ReturnOfDocumentId is not null)
        {
            if (partner?.Id != PartnerId || purpose != Purpose) throw new DomainException(Messages.ReturnHeaderLocked);
            Remark = remark;
            return;
        }
        if (purpose == IssuePurpose.Return) throw new DomainException(Messages.PurposeReturnReserved);
        partner?.EnsureUsableFor(Type);
        // A delivery against a sales order keeps the order's customer and the purpose Sale: nothing in a save can change them.
        if (SalesOrderId is not null && (partner?.Id != PartnerId || purpose != IssuePurpose.Sale)) throw new DomainException(Messages.DeliveryHeaderLocked);
        // An issue says why stock leaves (UX: required); checked before anything changes, so a refusal leaves the draft as it was.
        var newPurpose = Type == DocumentType.Issue ? purpose ?? throw new DomainException(Messages.PurposeRequired) : (IssuePurpose?)null;
        Partner = partner;
        PartnerId = partner?.Id;
        Purpose = newPurpose;
        Remark = remark;
    }

    /// <summary>Replaces every line of a Draft. Removed lines are deleted as orphans by the persistence layer.</summary>
    public void ReplaceLines(IEnumerable<StockDocumentLine> lines)
    {
        EnsureEditable();
        _lines.Clear();
        _lines.AddRange(lines);
    }

    /// <summary>Adds lines to a Draft. The call that brings the first lines completes the create (the number is assigned before it) and raises <see cref="StockDocumentCreated"/>: the audit row of a create counts the lines.</summary>
    public void AddLines(IEnumerable<StockDocumentLine> lines)
    {
        EnsureEditable();
        var isNew = _lines.Count == 0; // a saved Draft always has lines, so no lines yet means the create is being completed
        _lines.AddRange(lines);
        if (isNew) Raise(new StockDocumentCreated(No, Type, WarehouseId, _lines.Count, Link.Kind, _linkedNo));
    }

    /// <summary>
    /// Values the lines of an issue that has not posted yet at the current average cost of each product, so the amount an approver sees (and the
    /// approval rules test) is the value of what is leaving. Posting books the real cost over it (BR-05). Receipts carry their entered cost and
    /// are left alone, as is any issue that already posted.
    /// </summary>
    public void EstimateIssueCosts(IReadOnlyDictionary<int, decimal> averageCostByProduct)
    {
        if (Type != DocumentType.Issue || !DocumentStatuses.IsOpen(Status)) return;
        foreach (var line in _lines) line.EstimateIssueCost(averageCostByProduct.GetValueOrDefault(line.ProductId));
    }

    /// <summary>
    /// A receipt saved by someone who may not see or enter cost (Warehouse staff) takes the last known cost of each product in the warehouse, or zero
    /// for a product never stocked there. Receiving at the average cost leaves the average unchanged, so a receipt without a price cannot drag the
    /// valuation of the stock towards zero. Other documents are left alone.
    /// </summary>
    public void ApplyKnownReceiptCosts(IReadOnlyDictionary<int, decimal> averageCostByProduct)
    {
        if (Type != DocumentType.Receipt) return;
        EnsureEditable();
        foreach (var line in _lines.Where(l => l.CostFromAverage)) line.SetKnownCost(averageCostByProduct.GetValueOrDefault(line.ProductId));
    }

    public void EnsureEditable()
    {
        if (Status != DocumentStatus.Draft)
            throw new DomainException(Messages.NotEditable(No, Status));
    }

    public void Submit(int userId, bool requiresApproval, DateTime utcNow, bool isLarge = false, bool requiresOverride = false)
    {
        if (Status != DocumentStatus.Draft)
            throw new DomainException(Messages.OnlyDraftCanSubmit(Status));
        BusinessRules.Ensure(new DocumentHasValidLinesRule(Lines));

        var before = Status;
        Status = DocumentStatus.Submitted;
        SubmittedBy = userId;
        SubmittedAt = utcNow;
        RequiresApproval = requiresApproval;
        IsLarge = requiresApproval && isLarge;
        RequiresOverride = requiresOverride;
        RejectionReason = null;
        RejectedBy = null;
        RejectedAt = null;
        Raise(new StockDocumentSubmitted(No, before, Status, RequiresApproval, IsLarge, RequiresOverride, TotalAmount));
    }

    /// <summary>
    /// Approves a Submitted document. A document that <see cref="RequiresOverride"/> needs the approver's reason for letting stock go
    /// below zero; it is stored trimmed and posting reads it later. A reason given for a document that needs none is ignored.
    /// </summary>
    public void Approve(int userId, bool allowSelfApproval, DateTime utcNow, string? overrideReason = null)
    {
        if (Status != DocumentStatus.Submitted)
            throw new DomainException(Messages.OnlySubmittedCanApprove(Status));
        if (!RequiresApproval)
            throw new DomainException(Messages.ApprovalNotNeeded);
        BusinessRules.Ensure(new SelfApprovalNotAllowedRule(SubmittedBy, userId, AllowsSelfReview(allowSelfApproval), Messages.SelfApproval));
        if (RequiresOverride)
        {
            overrideReason = Reason.Required(overrideReason, Messages.OverrideReasonRequired).Text;
        }

        var before = Status;
        Status = DocumentStatus.Approved;
        ApprovedBy = userId;
        ApprovedAt = utcNow;
        NegativeStockOverrideReason = RequiresOverride ? overrideReason : null;
        Raise(new StockDocumentApproved(No, before, Status, NegativeStockOverrideReason));
    }

    /// <summary>
    /// Rejection returns the document to Draft and keeps the (trimmed) reason and who returned it. The submit-time flags no longer describe a Draft.
    /// Like approval, it is a review: the submitter may not reject their own document unless self-approval is allowed (taking one's own submission back is <see cref="Recall"/>).
    /// </summary>
    public void Reject(string reason, int userId, bool allowSelfApproval, DateTime utcNow)
    {
        if (Status != DocumentStatus.Submitted)
            throw new DomainException(Messages.OnlySubmittedCanReject(Status));
        var why = Reason.Required(reason, Messages.RejectReasonRequired);
        BusinessRules.Ensure(new SelfApprovalNotAllowedRule(SubmittedBy, userId, AllowsSelfReview(allowSelfApproval), Messages.SelfRejection));

        var before = Status;
        Status = DocumentStatus.Draft;
        RejectionReason = why.Text;
        RejectedBy = userId;
        RejectedAt = utcNow;
        SubmittedBy = null;
        SubmittedAt = null;
        RequiresApproval = false;
        IsLarge = false;
        RequiresOverride = false;
        Raise(new StockDocumentRejected(No, before, Status, why.Text));
    }

    /// <summary>
    /// Takes a Submitted document back to Draft so its submitter can fix it: same number, same lines. Nothing was approved yet, so there is
    /// nothing to void; the submit-time facts no longer describe a Draft, and submitting again assesses the approval rules from scratch. It is
    /// not a rejection: no reason is kept, so the draft does not count as Returned. Who may do it is <see cref="DocumentActionPolicy.MayRecall"/>.
    /// </summary>
    public void Recall()
    {
        if (Status != DocumentStatus.Submitted)
            throw new DomainException(Messages.OnlySubmittedCanRecall(No, Status));

        var before = Status;
        var requiredApproval = RequiresApproval;
        Status = DocumentStatus.Draft;
        SubmittedBy = null;
        SubmittedAt = null;
        RequiresApproval = false;
        IsLarge = false;
        RequiresOverride = false;
        Raise(new StockDocumentRecalled(No, before, requiredApproval, Status));
    }

    /// <summary>
    /// Cancels a Draft, a Submitted or an Approved document. Cancelling an approved document is a reviewer's decision that the stock-moving
    /// step will not happen, so it must say why (at least <see cref="Limits.ReasonMinLength"/> characters once trimmed). Nothing was posted, so
    /// no stock changes; who approved and when stays on the document as history.
    /// </summary>
    public void Cancel(string? reason)
    {
        if (Status is not (DocumentStatus.Draft or DocumentStatus.Submitted or DocumentStatus.Approved))
            throw new DomainException(Messages.OnlyDraftSubmittedOrApprovedCanCancel(Status));
        if (Status == DocumentStatus.Approved)
        {
            reason = Reason.Required(reason, Messages.CancelApprovedReasonRequired).Text;
        }
        var before = Status;
        Status = DocumentStatus.Cancelled;
        CancelReason = reason;
        Raise(new StockDocumentCancelled(No, before, Status, CancelReason));
    }

    public void EnsureCanPost()
    {
        if (!CanPost)
            throw new DomainException(Status == DocumentStatus.Submitted
                ? Messages.ApprovalRequiredToPost
                : Messages.CannotPostInStatus(Status));
    }

    /// <param name="overrideUsed">A line took stock below zero under the approver's override (BR-03): the posting run knows it, the audit row of the posting prints it.</param>
    public void MarkPosted(int userId, DateTime utcNow, bool overrideUsed)
    {
        EnsureCanPost();
        var before = Status;
        Status = DocumentStatus.Posted;
        PostedBy = userId;
        PostedAt = utcNow;
        Raise(new StockDocumentPosted(No, before, Status, overrideUsed, Link));
    }

    /// <param name="reversedBy">The user who reverses it; a real user id (above zero), never a placeholder: a reversed document must always say who reversed it.</param>
    public void MarkReversed(string reason, DateTime utcNow, int reversedBy)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(reversedBy, 0);
        if (Status != DocumentStatus.Posted)
            throw new DomainException(Messages.OnlyPostedCanReverse);
        var why = Reason.Required(reason, Messages.ReverseReasonRequired);

        var before = Status;
        Status = DocumentStatus.Reversed;
        ReversalReason = why.Text;
        ReversedAt = utcNow;
        ReversedBy = reversedBy;
        Raise(new StockDocumentReversed(No, before, Status, why.Text));
    }
}
