using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Ims.Infrastructure.Persistence;

/// <summary>A child whose change revises its root (<see cref="TouchedRoots"/>).</summary>
/// <param name="Root">The aggregate root whose ROW_VERSION covers the child.</param>
/// <param name="Child">The child entity.</param>
/// <param name="ForeignKey">The property of the child that holds the key of its root.</param>
/// <param name="Counts">Whether the change of the child is one that revises the root. Asked before the save turns a physical delete into a soft delete.</param>
public sealed record TouchedRoot(Type Root, Type Child, string ForeignKey, Func<EntityEntry, bool> Counts);
