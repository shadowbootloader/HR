using System.Data;
using HR.Composition;
using HR.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HR.Tests;

public class AppCompositionFactoryTests
{
    [Fact]
    public void Factory_IsSingleton_AndCreatesIndependentClosedContexts()
    {
        using var provider = AppComposition.Build();
        var firstFactory = provider.GetRequiredService<IDbContextFactory<PersonnelDbContext>>();
        var secondFactory = provider.GetRequiredService<IDbContextFactory<PersonnelDbContext>>();
        Assert.Same(firstFactory, secondFactory);

        using var first = firstFactory.CreateDbContext();
        using var second = firstFactory.CreateDbContext();

        Assert.False(ReferenceEquals(first, second));
        Assert.Equal(ConnectionState.Closed, first.Database.GetDbConnection().State);
        Assert.Equal(ConnectionState.Closed, second.Database.GetDbConnection().State);
    }

    [Fact]
    public void RootProvider_DoesNotResolvePersonnelDbContext()
    {
        using var provider = AppComposition.Build();

        Assert.Null(provider.GetService<PersonnelDbContext>());
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<PersonnelDbContext>());
    }
}
