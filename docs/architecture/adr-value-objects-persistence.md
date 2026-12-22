# ADR: how a value object is stored (EF Core 10 mapping of `Money` on `PriceListItem.ListPrice`)

Status: Proposed 2026-12-04 by the DDD-18 spike, for review by `deep-reviewer` (database shape). Accepted when that review merges. No owner decision is needed: the stop conditions of the slice (the snapshot text changes, or a statement changes) did not occur for the chosen mapping.
Inputs: `docs/architecture/ddd-roadmap.md` (2.7, the hard constraints in section 3, the DDD-18 card), `docs/team/ENGINEERING-PRACTICES.md` (value objects are "stored in the same columns as today (EF value converters)"), the code on `main` at `eaefdf0`.
Evidence: `tests/Ims.Api.Tests/Tests/Persistence/ValueObjectMappingSpikeTests.cs` (18 cases, real SQL Server, run in CI with the rest of the Api suite) and its helpers in `tests/Ims.Api.Tests/Support/MoneyMapping`. Every "proved" below names a test. Production code is not changed by this slice: `PriceListItem.ListPrice` is still a `decimal` until DDD-20.

## 1. Decision in short

1. **A value converter, one per value object, set on the property.** `MoneyConverter : ValueConverter<Money, decimal>` (`money => money.Value`, `column => Money.Rounded(column)`), applied as `e.Property(x => x.ListPrice).HasConversion<MoneyConverter>().HasColumnType(SqlTypes.Money)`. The spike keeps the converter and the line in test code on purpose. DDD-19 runs before DDD-20, so DDD-19 creates the first production converter, `Infrastructure/Persistence/ConversionFactorConverter.cs`, and the first `HasConversion` line in `AppDbContext`; DDD-20 adds `MoneyConverter.cs` beside it, DDD-21 and DDD-22 the converters of the other value objects when a column adopts one. One file per converter, because the architecture test `EveryTypeFile_IsNamedAfterItsType` allows no shared file.
2. **The column does not change.** Same name `ListPrice`, `decimal(18,2)`, NOT NULL, no default, same unique index with `INCLUDE (ListPrice)` and the same check `[ListPrice] > 0`. The migration differ finds no operation and the snapshot text of the entity is identical to the committed one, so no migration and no snapshot edit.
3. **Complex property: rejected for this column.** EF cannot name a member of a complex type in an index include list (the model does not build); with the include dropped it needs a migration (drop and create of the unique index) and the snapshot text changes. **Owned type: rejected without a build** (section 5).
4. **Level 1 stays the rule for every column SQL adds up**, as the roadmap says (2.7). The converter keeps a `decimal` for sums and arithmetic: a member of the value object cannot be turned into SQL (proved for member access, section 6), so `Sum(l => l.Amount.Value)` will not translate. `ListPrice` is not summed anywhere.
5. **The row audit must write the provider value** (DDD-19): the entry's value is the `Money` object and serializes to `{"Value":12.50,...}`, not to `12.50`. Done in DDD-19 (`AuditProviderValue`, section 10).

## 2. What the application does with `ListPrice` today

| Site | What it does with the column |
|---|---|
| `PriceListItemPricesSpec` (price lookup) | `Where(PriceListId, ProductId in ...)`, `Select(new PriceListItemPrice(ProductId, UomId, ListPrice))`, reads the unique index alone (it includes the price) |
| `PriceListWithItemsSpec`, `PriceListReader` | loads the list with its items (Include) and copies `i.ListPrice` into `PriceListItemDto` |
| `PriceList.ReplaceItems` | compares prices in memory (`kept.ListPrice != item.ListPrice`) and reprices a kept item |
| `AppDbContext` | `HasColumnType(SqlTypes.Money)`, the unique index with `IncludeProperties`, the check constraint, `TouchPriceListsWithChangedItems` (keyed on the type `PriceListItem` and `PriceListId`) |

No query filters, orders, sums, searches or groups by `ListPrice` (grep of `src`). `EfPriceListLabelReader`, the "price list labels" reader, reads the SKU of a product and the code of a unit only; it never touches the price. `PriceListItem` is not in the row-audited set (`AppDbContext.Audited`): a price change reaches the audit log through `PriceListAuditSubscriber` (the words in `ListPriceChanges`), from domain facts.

## 3. The candidates and the test of each

The spike cannot change `PriceListItem` (that is DDD-20), so `MoneyPriceListItem` (test code) has the shape it would get, and `SpikeModelCustomizer` puts it into the real `AppDbContext` model in its place with every rule the real entity has. The same customizer builds the candidates, so a difference between two of them is the mapping and nothing else. The migration check compares the model with the last committed snapshot exactly as `HasPendingModelChanges` does, and a control (the converter on a `decimal(18,4)` column) proves the check can fail.

| Question | Converter (chosen) | Complex property | Test |
|---|---|---|---|
| Model builds | yes | no, with the index as it is today: `The include property 'ListPrice.Value' ... was not found` | `A_complex_property_cannot_keep_the_price_in_the_include_list...` |
| Migration needed | none (no operation) | with the include dropped: `DropIndex` and `CreateIndex` of `IX_PriceListItem_PriceListId_ProductId_UomId` | `The_converter_mapping_needs_no_migration...`, `A_complex_property_with_the_index_as_EF_allows_it...` |
| Column, index, check, FKs | identical lines to today's (`TableFacts`), including `decimal(18,2) null=False` and `include=(ListPrice)` | the price is no longer in the index, so the price lookup would no longer read the price from the index alone | `The_converter_mapping_gives_the_table_exactly_...` |
| Snapshot text of the entity | byte-identical: `b.Property<decimal>("ListPrice").HasColumnType("decimal(18,2)")`, the snapshot never names `Money` | changes: a `b.ComplexProperty(typeof(Dictionary<string, object>), "ListPrice", ...)` block replaces the property | `The_converter_mapping_writes_the_same_text_into_the_model_snapshot...` |
| Owner decision (roadmap section 6, item 3) | not needed | needed | |

The snapshot text is generated with the design-time services (the code path of `dotnet ef migrations add`) from the spike model and from the committed snapshot, and only the entity block is compared, with the spike's type name replaced by `Ims.Domain.PriceListItem`. The relationship blocks of the two differ in navigation lines (the spike has no `PriceList.Items`); the foreign keys are compared in the migration differ and in `TableFacts`.

## 4. The aspects the slice had to settle

**Column name, type, nullability, precision.** Unchanged (above). The converter rounds on read (`Money.Rounded`, a no-op for a stored value that already has two places, and the same half-away-from-zero rule SQL Server uses into `decimal(18,2)`, pinned by `MoneyPrecisionTests`), and a `Money` already has two places on write. A price of `0.01`, `12.5`, `12.50`, `100` and `999999999.99` comes back as the same `Money` with scale 2 and the column holds `0.01`, `12.50`, `12.50`, `100.00`, `999999999.99` (`A_price_read_through_the_converter_is_the_stored_value_with_two_places`). `Money?` on a nullable column was not exercised here (no column of this slice is nullable): DDD-19 proves it with its first test, on `ApprovalRule`.

**Change tracking and row version.** `Money` is a record struct, so the default value comparer is value equality: saving `7.50` over `7.5` leaves the entry `Unchanged` and sends no statement; saving `8.25` sends exactly one write, marks `ListPrice` modified and moves the item's `ROW_VERSION` (`A_price_saved_through_the_converter_lands_in_the_same_column...`). The Touch rule that moves the price list's own row version is keyed on the CLR type `PriceListItem` and on `PriceListId`, neither of which changes in DDD-20, but the spike entity is another CLR type, so this test cannot run it: DDD-20 keeps `PriceListConcurrencyTests` as the net and the PR says so.

**Query translation.** For the queries of section 2 the statement is the same text with the converter as without it, parameter names aside, and the answers are the same:
- the price lookup, written as the specification writes it (the hand-written query equals `PriceListItemPricesSpec`'s statement), with `new PriceListItemPrice(ProductId, UomId, i.ListPrice.Value)` in the last `Select`: EF reads the column, converts it and takes `.Value` on the client, so `PriceListItemPrice` keeps its `decimal` (`The_price_lookup_statement_is_the_same_text...`);
- the list with its products and units (`The_statement_that_reads_a_list_with_its_products_and_units...`);
- the label reader (`EfPriceListLabelReader`) reads the SKU of a product and the code of a unit and never touches the `PriceListItem` table, so the converter cannot reach it; the test (`The_price_list_label_reader_never_touches_the_price_list_item_table...`) pins that, not a translation.

What a converted property translates and what it does not, for the day a report needs it (`What_translates_with_a_converter_and_what_does_not`, `A_comparison_an_order_and_a_maximum...`): `OrderBy`, `==`, `Contains` over a list of `Money`, `Max`, and `>` (the struct's operator becomes the SQL comparison of the column) translate and answer like the decimal column. A member does not: `Sum(i => i.ListPrice.Value)` and `Where(i => i.ListPrice.Value > 10m)` throw `InvalidOperationException` at translation. The roadmap's claim that a converter cannot translate `Contains` or a comparison is therefore wrong for those two (see 7); its claim about `Sum` and member access holds.

**Row audit and `AuditPayloadScrubber`.** The scrubber works by the NAME of a key and finds the restricted names from the `[VisibleWith]` tags of the Domain properties; a value object changes neither (the property keeps its name and its tag), so the key `ListPrice` is withheld from a caller without `pricelist.manage` in either payload shape. What changes is the payload: `AppDbContext.CollectAudit` and `After` read `Property.CurrentValue` and `OriginalValue`, which are the `Money` object after the change, and serialize it to `{"ListPrice":{"Value":12.50,"IsWithinLineLimit":true}}` instead of `{"ListPrice":12.50}` (`The_row_audit_must_write_the_column_value_not_the_object...`). Stored audit rows are history and must keep their shape, so DDD-19 serializes the provider value, but ONLY for a property whose converter belongs to a value object (the converter's model type is an `IValueObject`): the helper asks the property's converter and converts through it, and writes every other property as it does today. It must NOT run every audited property through `GetValueConverter()?.ConvertToProvider(value)`: the model gives every `DateTime` the `UtcKindConverter` (`ConfigureConventions`), which turns `DateTimeKind.Local` into UTC, so a Local value that prints with its offset (`2026-12-06T10:00:00+08:00`) today would print as `2026-12-06T02:00:00Z`, and a historic payload would change. The hazard is pinned on `main` (`A_local_DateTime_prints_with_its_offset_but_its_provider_value_prints_in_UTC`) and DDD-19's own tests pin the rule. Its first test pins today's payloads on `main`. `PriceListItem` is not row-audited, so this slice changes no audit row.

**JSON and DTO contract.** Unchanged and untested here because nothing on the wire moves: `PriceListItemDto`, `PriceListItemInput` and `PriceListItemPrice` keep their `decimal` (the architecture test `ValueObjectsStayOffTheWire` forbids a value object on a request or response), and `OpenApiDocumentTests` and `JsonDifferenceTests` pass unchanged.

## 5. Candidates that were not built, and why

- **Owned type.** An owned type is an entity type that EF tracks with a key; `Money` is a struct with no identity, and EF 10 gives value objects of that kind the complex property. Not built: reasoned from the EF documentation, not proved here.
- **Convention for every `Money` property** (`Properties<Money>().HaveConversion<MoneyConverter>()`). It would save one line per column, but `Quantity`, `UnitCost` and `ConversionFactor` have different column types, so the rule would be per type and not uniform. Not proved here; per property, as every other column is configured today, needs no new idea.
- **A second, read-only property of the primitive** next to the converted one (the roadmap's variant "converter plus read-side primitive column"). Not needed for `ListPrice`; it stays available for a summed column if level 1 is ever judged not enough, and it needs its own proof then.

## 6. Decision table per column family (for DDD-19 to DDD-22)

| Family | Columns | Mapping | Basis |
|---|---|---|---|
| Not summed, not searched, not ordered in SQL | `PriceListItem.ListPrice`, `UomConversion.Factor` (and the two `ApprovalRule` thresholds, see section 10 for why they stay decimals for now) | converter on the property, same `HasColumnType`; read sites that need a `decimal` take `.Value` in the last `Select` | proved for `ListPrice`; `Factor` adopted in DDD-19 with its own payload, statement and converter tests (section 10). `Product.SafetyStock` was listed here by mistake: SQL compares and multiplies it (section 10), so it belongs in the next row |
| Summed, multiplied or rounded in SQL | `Product.SafetyStock`, `SalesOrderLine` and `PurchaseOrderLine` amounts, `StockDocumentLine` amounts and base quantities, `StockBalance` quantities and average, ledger deltas, `ReorderQuery`, `EfStockSummaryReader` | stay at level 1 (domain signatures take value objects, the property stays a `decimal`) | proved for MEMBER ACCESS only: `Sum` over `.Value` and a `.Value` comparison in a predicate do not translate (`What_translates_with_a_converter_and_what_does_not`). Not proved: that the struct's own operators (`+`, `-`) or a `Sum` over the converted property itself fail, or what they would send. DDD-21 and DDD-22 prove that with a `ToQueryString` test on the column before they pick level 1 or level 2 |
| Complex property | none | rejected for `ListPrice`; not evaluated for the summed columns (it would still change the snapshot text and so needs the owner, roadmap section 6 item 3, which keeps its default answer "no") | `A_complex_property_with_the_index_as_EF_allows_it...` |

## 7. Corrections to the roadmap

Section 2.7 of `ddd-roadmap.md` said a converter alone cannot carry a value object onto a column that SQL "adds up, multiplies, searches or sorts", and section 7 said it "cannot translate `Sum`, member access or `Contains`". This spike shows that sorting, `Contains` over a list of the value object, `==`, `>` and `Max` DO translate; `Sum`, arithmetic and any member access in a predicate do not. It changes no slice. The roadmap now points here.

## 8. Consequences

- DDD-19 (opus, audit): DONE as section 10 says: provider values in the row audit, `UomConversion.Factor` adopted; the thresholds and `SafetyStock` stay decimals, with the reasons and the way back.
- DDD-20 (normal): `PriceListItem.ListPrice` becomes a `Money` with the one line in `AppDbContext`; the lookup and the reader take `.Value`; this spike's tests are repointed at the real entity (the customizer, `MoneyPriceListItem` and the red/green control go) and `PriceListConcurrencyTests`, `PriceListAuditRowsTests`, `SchemaShapeTests` and the byte-identical snapshot (`git diff --exit-code` on it) are the net.
- The test project references `Microsoft.EntityFrameworkCore.Design` (the same version as `Ims.Infrastructure`, no new package) to generate the snapshot text. If a later slice drops the snapshot-text test, the reference goes with it.
- The spike's customizer copies the audit-column and query-filter lines of `ConfigureAuditColumns` (it is private and not idempotent). A drift between the copy and the original shows as a migration operation in `The_converter_mapping_needs_no_migration...`.

## 9. Not verified

- The tests ran on SQL Server LocalDB (the harness default is the CI container); `decimal(18,2)` behaviour is the same on both, and CI runs the same tests on the container.
- `Money?`, `Quantity` and `UnitCost` through the row audit were proved in memory only (`AuditProviderValueTests`: a probe model with test-code converters, nullable `Money?` included); none of them is on a production column yet, so a `Money?` on a nullable column was not run against SQL Server. `ConversionFactor` was proved end to end (real SQL Server, payload and statement tests).
- The Touch rule of the price list and the retry paths with a converted property are not run in the spike (section 4).
- The PL3 k6 scenario was not rerun: no statement changes, so no plan changes (the same text, by test), but a measurement was not made.
- EF Core 10.0.15 was used. A later EF version may change what a complex type can do (include lists in particular); the complex-property tests would then fail on purpose and this ADR is revisited.


## 10. DDD-19: what the row audit does now, and what adopted

**The rule.** `AuditProviderValue.Of(property, value)` (`Infrastructure/Persistence`) is what `CollectAudit` and `After` call for every value they write. A property whose converter has a value object as its model type (`IValueObject`, `Money?` included; null stays null) is written as the converter's provider value, the decimal of the column with the scale the value object holds. Every other property is written as it was. Proved: `AuditProviderValueTests` (a probe model with `Money?`, `Quantity?`, `UnitCost`, `ConversionFactor`, a `DateTime` with the model's `UtcKindConverter`, an enum converted to text, a plain decimal) and `AuditDateTimePayloadTests` (the hazard of converting everything).

**What adopted.** `UomConversion.Factor` is a `ConversionFactor` (`ConversionFactorConverter`, `decimal(18,6)` unchanged). The payload texts of 12, 12.5, 12.50 and 12.1234567 are identical before and after (`RowAuditDecimalPayloadTests`, written and green on `main` first, red with the factor adopted and the audit unchanged: `{"Value":12.5` in place of `12.5`, green with `AuditProviderValue`); the statement that reads a product with its conversions is the same text (`ProductReadStatementPinTests`, a literal pinned on `main`, the member `.Value` is taken in the last `Select`). The snapshot and the migrations did not change. A column that holds zero (0.0000004 is above zero when entered and 0.000000 once SQL Server rounds it) loads through `ConversionFactor.FromStored`, which keeps the value AND the scale without validating, so the audit before-image and the product JSON still print `0.000000` and the factor still refuses to convert, as the decimal did, instead of throwing on read (`ValueObjectConverterTests`, `ConversionFactorTests`, and in `RowAuditDecimalPayloadTests` the zero-row and deleted-row cases). An earlier version mapped zero to `default`, which printed `0`; the review caught it.

**What did not adopt, and why (each is a stop condition of the slice, not a skipped item).**

| Property | Why it stays a `decimal` | Way back |
|---|---|---|
| `ApprovalRule.AmountThreshold` (as `Money`) | A `Money` has always two places and the row audit prints the amount as it was entered: 12, 12.5 and 12.50 are three different after-images today (`RowAuditDecimalPayloadTests`). A `Money` would print `12.00` for all three, so a stored-row text changes. Same reason as `SalesOrderSummary.SellingAmount` (`PrimitiveBaseline` note) | an owner decision that an audit row may print two places; then the property becomes `Money?` with the converter and the helper of this slice, and the payload tests change on purpose |
| `ApprovalRule.QtyThreshold` (as `Quantity`) | Every `Quantity` factory refuses a fifth decimal or a value above the limit (`QtyTooLarge`), or rounds it. Neither the domain nor the request validator has a precision rule for this threshold, so a threshold of 1.23456 is accepted today and printed as 1.23456 (the column keeps 1.2346). Adopting it would turn an accepted request into a 400 or change the printed text | a request validator rule with the owner's word on the contract, then the adoption |
| `Product.SafetyStock` (as `Quantity`) | SQL compares and multiplies it with the decimal `QtyOnHand` and `OnOrder` (`LowStockRule`, `LowStockQuery`, `ReorderQuery` lines 68 and 91, `StockRowsSpec`); a member of a converted property does not translate (section 4). It sits with the columns SQL works on (section 6) | DDD-21 and DDD-22 when `QtyOnHand` becomes a `Quantity` too, with a `ToQueryString` test of the three queries first |

`PrimitiveBaseline` is 76 (was 77 on main after DDD-21): the one property that moved. `AuditThroughEventsOnly` stays 7 (its value on main) (no `audit.Record` call changed).
