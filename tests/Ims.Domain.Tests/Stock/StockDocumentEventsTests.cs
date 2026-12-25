using System.Globalization;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-16: the stock document is an aggregate root. It raises one domain event for each change the audit trail records today (create, submit, approve, reject, recall, cancel) and carries exactly what the
/// audit payload prints (docs/architecture/ddd-roadmap.md 2.4, the twin of <c>PurchaseOrderEventsTests</c>); a refused change raises nothing. Posting and reversal raise <see cref="StockDocumentPosted"/> and <see cref="StockDocumentReversed"/> (DDD-17). <c>StockDocumentAuditSubscriberTests</c> turns the events into the rows.
/// </summary>
public class StockDocumentEventsTests
{
    private const string Number = "RCV-WH1-2601-0001";

    private static StockDocument NewReceiptDraft()
    {
        var doc = StockDocument.Create(DocumentType.Receipt, NewWarehouse(), NewSupplier(), null, null, Creator, Now).WithId(1);
        doc.AssignNumber(DocumentNumber.FromStored(Number));
        return doc;
    }

    /// <summary>A Draft receipt of one line (5 x <paramref name="cost"/>) as the create handler builds it, with the events of its creation cleared so that a test sees only what it does next.</summary>
    private static StockDocument Draft(decimal cost = 2m)
    {
        var doc = NewReceiptDraft();
        doc.AddLines([NewLine(NewProduct(), DocumentType.Receipt, 5m, cost, lineId: 1)]);
        doc.ClearDomainEvents();
        return doc;
    }

    private static StockDocument SubmittedForApproval(bool large = false, bool overrides = false)
    {
        var doc = Draft();
        doc.Submit(Submitter, requiresApproval: true, Now, large, overrides);
        doc.ClearDomainEvents();
        return doc;
    }

    private static TEvent Only<TEvent>(StockDocument doc) where TEvent : IDomainEvent => Assert.IsType<TEvent>(Assert.Single(doc.DomainEvents));

    // ----- the root -----
    [Fact]
    public void A_stock_document_is_an_aggregate_root_that_keeps_what_it_raised_until_the_unit_of_work_takes_it()
    {
        var doc = Draft();
        Assert.IsAssignableFrom<IAggregateRoot>(doc);
        doc.Submit(Submitter, requiresApproval: false, Now);
        doc.Recall();

        Assert.Equal(2, doc.DomainEvents.Count);
        Assert.Equal(doc.DomainEvents, doc.RaisedEvents.Select(r => r.Event));
        Assert.True(doc.RaisedEvents[0].Sequence < doc.RaisedEvents[1].Sequence);   // the dispatcher orders by it
        doc.ClearDomainEvents();
        Assert.Empty(doc.DomainEvents);
    }

    // ----- create -----
    [Fact]
    public void A_new_receipt_raises_Created_once_its_lines_are_in_and_carries_what_the_audit_row_prints()
    {
        var doc = StockDocument.Create(DocumentType.Receipt, NewWarehouse(), NewSupplier(), null, null, Creator, Now);
        Assert.Empty(doc.DomainEvents);   // the audit row of a create names the number and counts the lines: the first is assigned, the second is known only when the lines arrive
        doc.AssignNumber(DocumentNumber.FromStored(Number));
        Assert.Empty(doc.DomainEvents);

        doc.AddLines([NewLine(NewProduct(1, "A"), DocumentType.Receipt, 5m, 2m), NewLine(NewProduct(2, "B"), DocumentType.Receipt, 1m, 3m)]);

        var created = Only<StockDocumentCreated>(doc);
        Assert.Equal(new StockDocumentCreated(Number, DocumentType.Receipt, WarehouseId: 1, LineCount: 2, DocumentLinkKind.None, LinkedNo: null), created);
    }

    [Fact]
    public void A_new_issue_raises_Created_with_the_type_Issue()
    {
        var doc = StockDocument.Create(DocumentType.Issue, NewWarehouse(), NewCustomer(), IssuePurpose.Sale, null, Creator, Now);
        doc.AssignNumber(DocumentNumber.FromStored("ISS-WH1-2601-0001"));

        doc.AddLines([NewLine(NewProduct(), DocumentType.Issue, 5m)]);

        Assert.Equal(new StockDocumentCreated("ISS-WH1-2601-0001", DocumentType.Issue, 1, 1, DocumentLinkKind.None, null), Only<StockDocumentCreated>(doc));
    }

    [Fact]
    public void More_lines_on_a_document_that_already_has_lines_raise_nothing()
    {
        var doc = Draft();

        doc.AddLines([NewLine(NewProduct(2, "B"), DocumentType.Receipt, 1m, 3m)]);

        Assert.Empty(doc.DomainEvents);
    }

    [Fact]
    public void AddLines_called_twice_on_a_new_document_raises_one_Created_that_counts_the_first_lines_only()
    {
        var doc = NewReceiptDraft();

        doc.AddLines([NewLine(NewProduct(1, "A"), DocumentType.Receipt, 5m, 2m)]);
        doc.AddLines([NewLine(NewProduct(2, "B"), DocumentType.Receipt, 1m, 3m)]);   // the lines are there now: this is no longer the create

        Assert.Equal(new StockDocumentCreated(Number, DocumentType.Receipt, WarehouseId: 1, LineCount: 1, DocumentLinkKind.None, LinkedNo: null), Only<StockDocumentCreated>(doc));
        Assert.Equal(2, doc.Lines.Count);
    }

    [Fact]
    public void A_receipt_from_a_purchase_order_names_the_order_in_Created()
    {
        var order = PurchaseOrder.Create(NewWarehouse(), NewSupplier(), null, 11, Now).WithId(7);
        order.AssignNumber("PO-WH1-2601-0001");
        order.ReplaceLines([PurchaseOrderLine.Create(NewProduct(), 5m, null, 2m, null)]);
        order.Submit(11, requiresApproval: false, isLarge: false, Now);
        var receipt = StockDocument.CreateFromPurchaseOrder(order, 3, Now);
        receipt.AssignNumber(DocumentNumber.FromStored(Number));
        Assert.Empty(receipt.DomainEvents);

        receipt.AddLines([NewLine(NewProduct(), DocumentType.Receipt, 5m, 2m)]);

        Assert.Equal(new StockDocumentCreated(Number, DocumentType.Receipt, 1, 1, DocumentLinkKind.PurchaseOrder, "PO-WH1-2601-0001"), Only<StockDocumentCreated>(receipt));
    }

    [Fact]
    public void A_delivery_from_a_sales_order_names_the_order_in_Created()
    {
        var order = SalesOrder.Create(NewWarehouse(), NewCustomer(), null, 11, Now).WithId(7);
        order.AssignNumber("SO-WH1-2601-0001");
        order.ReplaceLines([SalesOrderLine.Create(NewProduct(), 5m, null, 2m, null)]);
        order.Submit(11, requiresApproval: false, isLarge: false, Now);
        var delivery = StockDocument.CreateFromSalesOrder(order, 3, Now);
        delivery.AssignNumber(DocumentNumber.FromStored("ISS-WH1-2601-0001"));

        delivery.AddLines([NewLine(NewProduct(), DocumentType.Issue, 5m)]);

        Assert.Equal(new StockDocumentCreated("ISS-WH1-2601-0001", DocumentType.Issue, 1, 1, DocumentLinkKind.SalesOrder, "SO-WH1-2601-0001"), Only<StockDocumentCreated>(delivery));
    }

    [Fact]
    public void A_return_names_the_document_it_returns_in_Created()
    {
        var sale = StockDocument.Create(DocumentType.Issue, NewWarehouse(), NewCustomer(), IssuePurpose.Sale, null, Creator, Now).WithId(10);
        sale.AssignNumber(DocumentNumber.FromStored("ISS-WH1-2601-0009"));
        sale.AddLines([NewLine(NewProduct(), DocumentType.Issue, 8m, lineId: 21)]);
        sale.Submit(Submitter, requiresApproval: false, Now);
        sale.MarkPosted(Approver, Now, overrideUsed: false);
        sale.ClearDomainEvents();
        var draft = StockDocument.CreateReturn(sale, Creator, Now);
        draft.AssignNumber(DocumentNumber.FromStored(Number));

        draft.AddLines([CreateReturnLine(NewProduct(), DocumentType.Receipt, 8m, null, remark: null, 1, 3m)]);

        Assert.Equal(new StockDocumentCreated(Number, DocumentType.Receipt, 1, 1, DocumentLinkKind.Return, "ISS-WH1-2601-0009"), Only<StockDocumentCreated>(draft));
    }

    [Fact]
    public void An_update_of_the_draft_raises_nothing_so_no_second_Created_and_no_business_row()
    {
        var draft = Draft();

        draft.UpdateHeader(NewSupplier(), null, "a remark");
        draft.ReplaceLines([NewLine(NewProduct(), DocumentType.Receipt, 1m, 1m, lineId: 1)]);
        draft.EstimateIssueCosts(new Dictionary<int, decimal>());
        draft.ApplyKnownReceiptCosts(new Dictionary<int, decimal>());

        Assert.Empty(draft.DomainEvents);   // an update was never audited as a business row: only the row-level audit sees it
    }

    // ----- submit -----
    [Fact]
    public void Submit_raises_Submitted_with_the_status_change_the_flags_and_the_amount()
    {
        var doc = Draft(cost: 2m);   // one line, 5 x 2.00

        doc.Submit(Submitter, requiresApproval: true, Now, isLarge: true, requiresOverride: true);

        Assert.Equal(new StockDocumentSubmitted(Number, DocumentStatus.Draft, DocumentStatus.Submitted, RequiresApproval: true, IsLarge: true, RequiresOverride: true, Amount: 10m), Only<StockDocumentSubmitted>(doc));
    }

    [Fact]
    public void Submit_of_a_document_that_needs_no_approval_carries_false_flags_and_a_large_flag_without_approval_is_dropped_as_the_state_does()
    {
        var doc = Draft();

        doc.Submit(Submitter, requiresApproval: false, Now, isLarge: true);

        var submitted = Only<StockDocumentSubmitted>(doc);
        Assert.Equal((false, false, false), (submitted.RequiresApproval, submitted.IsLarge, submitted.RequiresOverride));
        Assert.Equal((doc.RequiresApproval, doc.IsLarge, doc.RequiresOverride), (submitted.RequiresApproval, submitted.IsLarge, submitted.RequiresOverride));   // what the event says is what the document holds
    }

    [Theory]
    [InlineData("12", "12")]
    [InlineData("12.5", "12.5")]
    [InlineData("12.50", "12.50")]
    public void Submitted_keeps_the_scale_of_the_amount_as_computed_because_the_audit_row_prints_a_decimal_as_it_is(string cost, string printed)
    {
        var doc = NewReceiptDraft();
        var line = NewLine(NewProduct(), DocumentType.Receipt, 1m, decimal.Parse(cost, CultureInfo.InvariantCulture), lineId: 1);
        line.WithPrivate(nameof(StockDocumentLine.Amount), decimal.Parse(cost, CultureInfo.InvariantCulture));   // as the amount of a line is when it is not new: a capped average has none of the places, a stored one has two (a new line holds Money, so always two)
        doc.AddLines([line]);

        doc.Submit(Submitter, requiresApproval: false, Now);

        Assert.Equal(printed, Convert.ToString(Assert.IsType<StockDocumentSubmitted>(doc.DomainEvents.Last()).Amount, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Submitted_carries_the_total_of_the_document_also_when_a_line_is_capped_at_the_line_limit()
    {
        var doc = StockDocument.Create(DocumentType.Issue, NewWarehouse(), NewCustomer(), IssuePurpose.Sale, null, Creator, Now).WithId(1);
        doc.AssignNumber(DocumentNumber.FromStored("ISS-WH1-2601-0001"));
        var product = NewProduct();
        doc.AddLines([NewLine(product, DocumentType.Issue, 3m, lineId: 1), NewLine(NewProduct(2, "B"), DocumentType.Issue, 1m, lineId: 2)]);
        doc.EstimateIssueCosts(new Dictionary<int, decimal> { [product.Id] = Limits.MaxLineAmount, [2] = 4m });   // 3 x the limit is capped at the limit, 1 x 4.00 is not
        Assert.Equal(Limits.MaxLineAmount, doc.Lines[0].Amount);
        doc.ClearDomainEvents();

        doc.Submit(Submitter, requiresApproval: true, Now);

        var submitted = Only<StockDocumentSubmitted>(doc);
        Assert.Equal(doc.TotalAmount, submitted.Amount);   // what the audit row prints is what the document holds, not the uncapped product of quantity and cost
        Assert.Equal(Limits.MaxLineAmount + 4m, submitted.Amount);
    }

    [Fact]
    public void Submit_that_is_refused_raises_nothing()
    {
        var empty = NewReceiptDraft();
        var submitted = Draft();
        submitted.Submit(Submitter, requiresApproval: false, Now);
        submitted.ClearDomainEvents();

        Assert.Throws<DomainException>(() => empty.Submit(Submitter, requiresApproval: false, Now));   // no lines
        Assert.Throws<DomainException>(() => submitted.Submit(Submitter, requiresApproval: false, Now));   // not a Draft

        Assert.Empty(empty.DomainEvents);
        Assert.Empty(submitted.DomainEvents);
    }

    // ----- approve -----
    [Fact]
    public void Approve_raises_Approved_with_the_status_change_and_no_override_reason_when_none_is_needed()
    {
        var doc = SubmittedForApproval();

        doc.Approve(Approver, allowSelfApproval: false, Now, "ignored: this document needs no override");

        Assert.Equal(new StockDocumentApproved(Number, DocumentStatus.Submitted, DocumentStatus.Approved, NegativeStockOverrideReason: null), Only<StockDocumentApproved>(doc));
    }

    [Fact]
    public void Approve_of_an_override_carries_the_trimmed_reason_the_document_keeps()
    {
        var doc = SubmittedForApproval(overrides: true);

        doc.Approve(Approver, allowSelfApproval: false, Now, "  customer collecting today  ");

        var approved = Only<StockDocumentApproved>(doc);
        Assert.Equal("customer collecting today", approved.NegativeStockOverrideReason);
        Assert.Equal(doc.NegativeStockOverrideReason, approved.NegativeStockOverrideReason);
    }

    [Fact]
    public void Approve_that_is_refused_raises_nothing()
    {
        var self = SubmittedForApproval();
        var needsReason = SubmittedForApproval(overrides: true);
        var draft = Draft();

        Assert.Throws<DomainException>(() => self.Approve(Submitter, allowSelfApproval: false, Now));      // BR-07
        Assert.Throws<DomainException>(() => needsReason.Approve(Approver, allowSelfApproval: false, Now, "  "));   // an override needs its reason
        Assert.Throws<DomainException>(() => draft.Approve(Approver, allowSelfApproval: false, Now));      // not Submitted

        Assert.Empty(self.DomainEvents);
        Assert.Empty(needsReason.DomainEvents);
        Assert.Empty(draft.DomainEvents);
    }

    // ----- reject -----
    [Fact]
    public void Reject_raises_Rejected_with_the_status_change_and_the_trimmed_reason()
    {
        var doc = SubmittedForApproval();

        doc.Reject("  count it again  ", Approver, allowSelfApproval: false, Now);

        Assert.Equal(new StockDocumentRejected(Number, DocumentStatus.Submitted, DocumentStatus.Draft, "count it again"), Only<StockDocumentRejected>(doc));
        Assert.Equal("count it again", doc.RejectionReason);
    }

    [Fact]
    public void Reject_that_is_refused_raises_nothing()
    {
        var noReason = SubmittedForApproval();
        var self = SubmittedForApproval();
        var draft = Draft();

        Assert.Throws<DomainException>(() => noReason.Reject("   ", Approver, allowSelfApproval: false, Now));
        Assert.Throws<DomainException>(() => self.Reject("count it again", Submitter, allowSelfApproval: false, Now));
        Assert.Throws<DomainException>(() => draft.Reject("count it again", Approver, allowSelfApproval: false, Now));

        Assert.Empty(noReason.DomainEvents);
        Assert.Empty(self.DomainEvents);
        Assert.Empty(draft.DomainEvents);
    }

    // ----- recall -----
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Recall_raises_Recalled_with_the_status_and_whether_the_document_had_waited_for_approval(bool requiredApproval)
    {
        var doc = Draft();
        doc.Submit(Submitter, requiredApproval, Now);
        doc.ClearDomainEvents();

        doc.Recall();

        Assert.Equal(new StockDocumentRecalled(Number, DocumentStatus.Submitted, requiredApproval, DocumentStatus.Draft), Only<StockDocumentRecalled>(doc));
        Assert.False(doc.RequiresApproval);   // the event says what it WAS: the state has been cleared
    }

    [Fact]
    public void Recall_of_a_document_that_is_not_Submitted_raises_nothing()
    {
        var draft = Draft();

        Assert.Throws<DomainException>(draft.Recall);

        Assert.Empty(draft.DomainEvents);
    }

    // ----- cancel -----
    [Fact]
    public void Cancel_of_a_Draft_raises_Cancelled_with_a_null_reason_when_none_is_given()
    {
        var doc = Draft();

        doc.Cancel(null);

        Assert.Equal(new StockDocumentCancelled(Number, DocumentStatus.Draft, DocumentStatus.Cancelled, Reason: null), Only<StockDocumentCancelled>(doc));
    }

    [Fact]
    public void Cancel_carries_the_reason_the_document_stores()
    {
        var draft = Draft();
        var submitted = SubmittedForApproval();

        draft.Cancel("  Entered twice  ");
        submitted.Cancel("Supplier changed the order");

        Assert.Equal(draft.CancelReason, Only<StockDocumentCancelled>(draft).Reason);
        Assert.Equal(("Supplier changed the order", DocumentStatus.Submitted), (Only<StockDocumentCancelled>(submitted).Reason, Only<StockDocumentCancelled>(submitted).StatusBefore));
    }

    [Fact]
    public void Cancel_of_an_Approved_document_carries_the_trimmed_reason()
    {
        var doc = SubmittedForApproval();
        doc.Approve(Approver, allowSelfApproval: false, Now);
        doc.ClearDomainEvents();

        doc.Cancel("  Customer withdrew the order  ");

        Assert.Equal(new StockDocumentCancelled(Number, DocumentStatus.Approved, DocumentStatus.Cancelled, "Customer withdrew the order"), Only<StockDocumentCancelled>(doc));
    }

    [Fact]
    public void Cancel_that_is_refused_raises_nothing()
    {
        var approved = SubmittedForApproval();
        approved.Approve(Approver, allowSelfApproval: false, Now);
        approved.ClearDomainEvents();
        var posted = Draft();
        posted.Submit(Submitter, requiresApproval: false, Now);
        posted.MarkPosted(Approver, Now, overrideUsed: false);
        posted.ClearDomainEvents();

        Assert.Throws<DomainException>(() => approved.Cancel(null));   // an approved document needs a reason
        Assert.Throws<DomainException>(() => posted.Cancel("too late"));

        Assert.Empty(approved.DomainEvents);
        Assert.Empty(posted.DomainEvents);
    }

    // ----- posting and reversal: DDD-17 -----
    private static StockDocument Approved()
    {
        var doc = SubmittedForApproval();
        doc.Approve(Approver, allowSelfApproval: false, Now);
        doc.ClearDomainEvents();
        return doc;
    }

    [Fact]
    public void Posting_raises_Posted_with_the_status_before_and_after_no_override_and_no_link()
    {
        var doc = Approved();

        doc.MarkPosted(Approver, Now, overrideUsed: false);

        Assert.Equal(new StockDocumentPosted(Number, DocumentStatus.Approved, DocumentStatus.Posted, OverrideUsed: false, DocumentLink.None), Only<StockDocumentPosted>(doc));
    }

    [Fact]
    public void Posting_a_submitted_document_that_needs_no_approval_carries_Submitted_as_the_status_before()
    {
        var doc = Draft();
        doc.Submit(Submitter, requiresApproval: false, Now);
        doc.ClearDomainEvents();

        doc.MarkPosted(Approver, Now, overrideUsed: false);

        Assert.Equal(DocumentStatus.Submitted, Only<StockDocumentPosted>(doc).StatusBefore);
    }

    [Fact]
    public void Posting_that_used_the_negative_stock_override_says_so()
    {
        var doc = Approved();

        doc.MarkPosted(Approver, Now, overrideUsed: true);

        Assert.True(Only<StockDocumentPosted>(doc).OverrideUsed);
    }

    [Fact]
    public void Posting_a_delivery_carries_the_link_to_its_order()
    {
        var order = SalesOrder.Create(NewWarehouse(), NewCustomer(), null, Creator, Now).WithId(33);
        order.AssignNumber("SO-WH1-2601-0001");
        order.ReplaceLines([SalesOrderLine.Create(NewProduct(), 5m, null, 10m, null)]);
        order.Submit(Creator, requiresApproval: false, isLarge: false, Now);
        var delivery = StockDocument.CreateFromSalesOrder(order, Creator, Now);
        delivery.AssignNumber(DocumentNumber.FromStored("ISS-WH1-2601-0001"));
        delivery.AddLines([NewLine(NewProduct(), DocumentType.Issue, 5m)]);
        delivery.Submit(Submitter, requiresApproval: false, Now);
        delivery.ClearDomainEvents();

        delivery.MarkPosted(Approver, Now, overrideUsed: false);

        Assert.Equal(new DocumentLink(DocumentLinkKind.SalesOrder, 33), Only<StockDocumentPosted>(delivery).Link);
    }

    [Fact]
    public void Posting_that_is_refused_raises_nothing()
    {
        var draft = Draft();
        var submitted = SubmittedForApproval();   // it needs an approval first

        Assert.Throws<DomainException>(() => draft.MarkPosted(Approver, Now, overrideUsed: false));
        Assert.Throws<DomainException>(() => submitted.MarkPosted(Approver, Now, overrideUsed: false));

        Assert.Empty(draft.DomainEvents);
        Assert.Empty(submitted.DomainEvents);
    }

    [Fact]
    public void Reversing_raises_Reversed_with_the_status_change_and_the_trimmed_reason()
    {
        var doc = Approved();
        doc.MarkPosted(Approver, Now, overrideUsed: false);
        doc.ClearDomainEvents();

        doc.MarkReversed("  customer returned the goods  ", Now, Approver);

        Assert.Equal(new StockDocumentReversed(Number, DocumentStatus.Posted, DocumentStatus.Reversed, "customer returned the goods"), Only<StockDocumentReversed>(doc));
    }

    [Fact]
    public void Reversing_that_is_refused_raises_nothing()
    {
        var notPosted = Approved();
        var posted = Approved();
        posted.MarkPosted(Approver, Now, overrideUsed: false);
        posted.ClearDomainEvents();

        Assert.Throws<DomainException>(() => notPosted.MarkReversed("customer returned the goods", Now, Approver));
        Assert.Throws<DomainException>(() => posted.MarkReversed("   ", Now, Approver));   // a reason is needed

        Assert.Empty(notPosted.DomainEvents);
        Assert.Empty(posted.DomainEvents);
    }

    [Fact]
    public void Posting_then_reversing_keeps_the_order_the_events_were_raised_in()
    {
        var doc = Approved();

        doc.MarkPosted(Approver, Now, overrideUsed: false);
        doc.MarkReversed("customer returned the goods", Now, Approver);

        Assert.Equal([typeof(StockDocumentPosted), typeof(StockDocumentReversed)], doc.DomainEvents.Select(e => e.GetType()));
        Assert.True(doc.RaisedEvents[0].Sequence < doc.RaisedEvents[1].Sequence);
    }
}
