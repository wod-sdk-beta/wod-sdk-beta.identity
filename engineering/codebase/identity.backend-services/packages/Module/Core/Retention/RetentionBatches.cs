using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace WoD.Sdk.Beta.Be.Identity.Core.Retention;

/// <summary>Deletes the rows a query selects in batches of ids, so one statement never holds a table's worth of locks.</summary>
internal static class RetentionBatches
{
    /// <summary>Deletes the due rows, <paramref name="batchSize"/> at a time, over at most <paramref name="maxBatches"/> statements.</summary>
    /// <typeparam name="TEntity">The row.</typeparam>
    /// <typeparam name="TKey">The key the batches order and match by.</typeparam>
    /// <param name="context">The context the rows live in.</param>
    /// <param name="due">The rows to delete.</param>
    /// <param name="id">The key of a row.</param>
    /// <param name="batchSize">The rows one statement removes.</param>
    /// <param name="maxBatches">The statements at most; the rest waits for the next call.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>How many rows were deleted.</returns>
    public static async Task<int> DeleteAsync<TEntity, TKey>(
        DbContext context,
        IQueryable<TEntity> due,
        Expression<Func<TEntity, TKey>> id,
        int batchSize,
        int maxBatches,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        // DELETE … WHERE id IN (SELECT id … ORDER BY id LIMIT n): the key lambda is rewritten onto the outer row.
        var batch = due.OrderBy(id).Select(id).Take(batchSize);
        var row = Expression.Parameter(typeof(TEntity), "row");
        var key = new ParameterReplacer(id.Parameters[0], row).Visit(id.Body);
        var inBatch = Expression.Lambda<Func<TEntity, bool>>(
            Expression.Call(typeof(Queryable), nameof(Queryable.Contains), [typeof(TKey)], batch.Expression, key),
            row);

        var total = 0;
        for (var round = 0; round < maxBatches; round++)
        {
            var deleted = await context.Set<TEntity>().Where(inBatch).ExecuteDeleteAsync(cancellationToken);
            total += deleted;
            if (deleted < batchSize)
                break;
        }

        return total;
    }

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
