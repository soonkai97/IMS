namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>The aggregates whose ROW_VERSION covers their children: a save that changes only a child moves the token of the root (DDD-23).</summary>
public enum RootKind { StockDocument, PurchaseOrder, SalesOrder, PriceList, Role, Product }

/// <summary>What a save does to the children while the root's own columns stay as they are.</summary>
public enum ChildEdit { Add, Change, Remove }
