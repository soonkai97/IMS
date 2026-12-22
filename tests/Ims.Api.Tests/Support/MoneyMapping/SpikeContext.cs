using Ims.Application;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Ims.Api.Tests.Support.MoneyMapping;

/// <summary>The real <c>AppDbContext</c> over a connection, with the model of one candidate (<typeparamref name="TCustomizer"/>), or with its own model when <see cref="Production"/> is used.</summary>
public static class SpikeContext
{
    public static AppDbContext Production(string connectionString, params IInterceptor[] interceptors) => Create(connectionString, interceptors, replace: null);

    public static AppDbContext With<TCustomizer>(string connectionString, params IInterceptor[] interceptors) where TCustomizer : SpikeModelCustomizer =>
        Create(connectionString, interceptors, replace: b => b.ReplaceService<IModelCustomizer, TCustomizer>()); // its own service provider, so its own cached model

    private static AppDbContext Create(string connectionString, IInterceptor[] interceptors, Action<DbContextOptionsBuilder<AppDbContext>>? replace)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connectionString).AddInterceptors(interceptors);
        replace?.Invoke(builder);
        return new AppDbContext(builder.Options, new FrozenClock());
    }
}
