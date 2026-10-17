using FlashSales.Domain.DomainObjects;
using Microsoft.EntityFrameworkCore;

namespace FlashSales.Infrastructure.Database
{
    public sealed class ChildrenSnapshot<TChild> where TChild : Entity
    {
        private readonly Dictionary<Guid, List<TChild>> _persisted = [];

        public void Capture(Guid rootId, IEnumerable<TChild> children)
            => _persisted[rootId] = [.. children];

        public void Apply(DbContext context, Guid rootId, IEnumerable<TChild> current, bool updateExisting = false)
        {
            var currentChildren = current.ToList();
            var persisted = _persisted.GetValueOrDefault(rootId) ?? [];

            var persistedIds = persisted.Select(child => child.Id).ToHashSet();
            var currentIds = currentChildren.Select(child => child.Id).ToHashSet();

            foreach (var child in currentChildren)
            {
                var entry = context.Entry(child);

                entry.State = entry.State == EntityState.Added || !persistedIds.Contains(child.Id)
                    ? EntityState.Added
                    : updateExisting ? EntityState.Modified : EntityState.Unchanged;
            }

            foreach (var removed in persisted.Where(child => !currentIds.Contains(child.Id)))
                context.Entry(removed).State = EntityState.Deleted;

            _persisted[rootId] = currentChildren;
        }
    }
}
