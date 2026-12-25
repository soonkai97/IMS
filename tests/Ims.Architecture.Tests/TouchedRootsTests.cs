using Ims.Application;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Ims.Architecture.Tests;

/// <summary>
/// DDD-23: a save that changes only a child must move the ROW_VERSION of its root, or the ETag a client holds stays valid across the edit. <see cref="TouchedRoots"/> declares the pairs. Every child
/// collection of the model is either declared there or listed here as not touched with the reason, so a new aggregate with children cannot be forgotten.
/// </summary>
public class TouchedRootsTests
{
    /// <summary>Pairs that are not touched, on purpose. A root that starts to hand out a concurrency token leaves this list (<see cref="ARootThatIsNotTouched_HandsOutNoToken"/>).</summary>
    private static readonly Dictionary<string, string> NotTouched = new()
    {
        ["User > UserWarehouse"] = "a user hands out no token: a save takes the roles lock and replaces the whole user",
        ["Product > ProductBarcode"] = "a product hands out no token: a save replaces the whole product and the last one wins",
        ["Product > UomConversion"] = "a product hands out no token: a save replaces the whole product and the last one wins",
    };

    private static IModel Model { get; } = BuildModel();

    private static IModel BuildModel()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=.;Database=NeverOpened").Options, new NoClock());
        return db.Model;
    }

    /// <summary>The child collections of the model. A collection of roots is a link between aggregates (the returns of a document), not a child.</summary>
    private static IReadOnlyList<INavigation> ChildCollections { get; } = Model.GetEntityTypes()
        .SelectMany(t => t.GetNavigations())
        .Where(n => n.IsCollection && !typeof(IAggregateRoot).IsAssignableFrom(n.TargetEntityType.ClrType))
        .ToList();

    private static string PairOf(Type root, Type child) => $"{root.Name} > {child.Name}";

    [Fact]
    public void EveryChildCollection_IsDeclared_OrListedAsNotTouched_ExactlyOnce()
    {
        var inModel = ChildCollections.Select(n => PairOf(n.DeclaringEntityType.ClrType, n.TargetEntityType.ClrType)).ToList();
        var classified = TouchedRoots.All.Select(t => PairOf(t.Root, t.Child)).Concat(NotTouched.Keys).ToList();

        Verify.NoOffenders(inModel.Except(classified), "Children whose change does not move the root's ROW_VERSION (declare the pair in TouchedRoots, or list it in NotTouched with the reason):");
        Verify.NoOffenders(classified.Except(inModel), "Pairs that are no child collection of the model any more (remove them):");
        Verify.NoOffenders(classified.GroupBy(p => p).Where(g => g.Count() > 1).Select(g => g.Key), "Pairs classified more than once:");
    }

    [Fact]
    public void TheDeclaredForeignKey_IsTheOneOfTheModel()
    {
        var offenders = TouchedRoots.All
            .Where(t => !ChildCollections.Any(n => n.DeclaringEntityType.ClrType == t.Root && n.TargetEntityType.ClrType == t.Child && n.ForeignKey.Properties.Select(p => p.Name).SequenceEqual([t.ForeignKey])))
            .Select(t => $"{PairOf(t.Root, t.Child)} by {t.ForeignKey}");

        Verify.NoOffenders(offenders, "The declared foreign key is not the one that joins the child to its root:");
    }

    [Fact]
    public void ARootThatIsNotTouched_HandsOutNoToken()
    {
        var contracts = Layers.TypesOf(Layers.Application).Where(t => t.GetProperty("ConcurrencyToken") is not null).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("RoleDto", contracts); // the rule is not vacuous

        var offenders = NotTouched.Keys.Where(pair => contracts.Contains(pair.Split(" > ")[0] + "Dto"));

        Verify.NoOffenders(offenders, "The root hands out a concurrency token that does not notice a change of these children (declare the pair in TouchedRoots):");
    }

    private sealed class NoClock : IClock
    {
        public DateTime UtcNow => default;
    }
}
