using System.Text.RegularExpressions;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.SqlServer.Design.Internal;
using Microsoft.Extensions.DependencyInjection;

namespace Ims.Api.Tests.Support.MoneyMapping;

/// <summary>What the tests ask of a model: the migration it would need, the table it maps, and the text of its snapshot.</summary>
public static partial class ModelFacts
{
    /// <summary>The operations <c>dotnet ef migrations add</c> would write for this context's model against the last committed snapshot (what <c>Database.HasPendingModelChanges()</c> answers yes or no to).</summary>
    public static IReadOnlyList<MigrationOperation> MigrationOperations(DbContext context) =>
        context.GetService<IMigrationsModelDiffer>().GetDifferences(
            CommittedSnapshot(context).GetRelationalModel(),
            context.GetService<IDesignTimeModel>().Model.GetRelationalModel());

    /// <summary>The model of the last committed snapshot (<c>AppDbContextModelSnapshot</c>), finalized and initialized as EF does before it compares it.</summary>
    public static IModel CommittedSnapshot(DbContext context)
    {
        var snapshot = context.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;
        if (snapshot is IMutableModel mutable)
        {
            try
            {
                snapshot = mutable.FinalizeModel();
            }
            catch (InvalidOperationException)
            {
                // finalized by an earlier call: the snapshot object is shared by every context of one service provider
            }
        }
        return context.GetService<IModelRuntimeInitializer>().Initialize(snapshot);
    }

    /// <summary>One line for each column, index, check constraint and foreign key of the table, in a fixed order: two models that map a table the same way give the same lines.</summary>
    public static IReadOnlyList<string> TableFacts(DbContext context, string table)
    {
        var t = context.GetService<IDesignTimeModel>().Model.GetRelationalModel().FindTable(table, null) ?? throw new InvalidOperationException($"No table {table} in the model.");
        var lines = new List<string>();
        lines.AddRange(t.Columns.Select(c => $"column {c.Name} {c.StoreType} null={c.IsNullable} default={c.DefaultValueSql ?? c.DefaultValue?.ToString()} computed={c.ComputedColumnSql} rowversion={c.IsRowVersion}"));
        lines.AddRange(t.Indexes.Select(i => $"index {i.Name} on ({string.Join(", ", i.Columns.Select(c => c.Name))}) unique={i.IsUnique} filter={i.Filter} include=({string.Join(", ", i.MappedIndexes.First().GetIncludeProperties() ?? [])})"));
        lines.AddRange(t.CheckConstraints.Select(c => $"check {c.Name}: {c.Sql}"));
        lines.AddRange(t.ForeignKeyConstraints.Select(f => $"foreign key {f.Name} ({string.Join(", ", f.Columns.Select(c => c.Name))}) -> {f.PrincipalTable.Name} on delete {f.OnDeleteAction}"));
        return lines.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The statement of a query with its parameters: the SELECT as EF sends it, with the names of the parameters made alike (a name comes from the variable that holds the value) and the VALUES of the
    /// DECLAREs dropped but their TYPES kept (<c>DECLARE @p decimal(18,2);</c>), so the same query asked on two contexts gives the same text when, and only when, the same SQL goes to the server:
    /// a parameter that is sent as another type (another precision, say) shows.
    /// </summary>
    public static string Statement(IQueryable query) =>
        ParameterName().Replace(DeclareValue().Replace(query.ToQueryString(), "DECLARE @p $1;"), "@p").Trim().ReplaceLineEndings("\n");

    [GeneratedRegex(@"^DECLARE @\w+ (.+?) = .*$", RegexOptions.Multiline)]
    private static partial Regex DeclareValue();

    [GeneratedRegex(@"@\w+")]
    private static partial Regex ParameterName();

    /// <summary>
    /// The entity's block of the model snapshot, as <c>dotnet ef migrations add</c> would write it into <c>AppDbContextModelSnapshot.cs</c> (its properties, key, indexes and table), with the entity named
    /// <paramref name="asName"/>. Compared as text, so a change in how a mapped property reaches the snapshot shows.
    /// </summary>
    public static string SnapshotBlock(DbContext context, IModel model, string entityName, string asName)
    {
        var services = new ServiceCollection().AddEntityFrameworkDesignTimeServices().AddDbContextDesignTimeServices(context);
#pragma warning disable EF1001 // the provider's design-time services are only reachable through this type, which is what "dotnet ef" itself uses
        new SqlServerDesignTimeServices().ConfigureDesignTimeServices(services);
#pragma warning restore EF1001
        using var provider = services.BuildServiceProvider();
        var text = provider.GetRequiredService<IMigrationsCodeGenerator>().GenerateSnapshot("Ims.Infrastructure.Persistence.Migrations", typeof(AppDbContext), "AppDbContextModelSnapshot", model);

        var start = text.IndexOf($"modelBuilder.Entity(\"{entityName}\", b =>", StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException($"{entityName} is not in the snapshot text.");
        var end = text.IndexOf("\n                });", start, StringComparison.Ordinal);
        return text[start..end].Replace(entityName, asName).ReplaceLineEndings("\n");
    }
}
