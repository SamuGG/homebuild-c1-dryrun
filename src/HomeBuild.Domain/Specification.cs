using System.Linq.Expressions;

namespace HomeBuild.Domain;

/// <summary>
/// C7 Lab 3: a named business rule about selection. The expression goes to EF Core's <c>Where</c> (translated to SQL);
/// <see cref="IsSatisfiedBy"/> runs the same rule in memory, compiled once.
/// </summary>
public class Specification<T>(Expression<Func<T, bool>> expression)
{
    private readonly Lazy<Func<T, bool>> compiled = new(expression.Compile);

    public Expression<Func<T, bool>> Expression { get; } = expression;

    public bool IsSatisfiedBy(T candidate) => compiled.Value(candidate);

    public Specification<T> And(Specification<T> other) => Combine(other, System.Linq.Expressions.Expression.AndAlso);

    public Specification<T> Or(Specification<T> other) => Combine(other, System.Linq.Expressions.Expression.OrElse);

    public Specification<T> Not() =>
        new(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(System.Linq.Expressions.Expression.Not(Expression.Body), Expression.Parameters));

    private Specification<T> Combine(Specification<T> other, Func<Expression, Expression, BinaryExpression> join)
    {
        ArgumentNullException.ThrowIfNull(other);
        var parameter = Expression.Parameters[0];
        // One parameter for both sides, so EF Core sees a single lambda.
        var right = new ReplaceParameter(other.Expression.Parameters[0], parameter).Visit(other.Expression.Body);
        return new(System.Linq.Expressions.Expression.Lambda<Func<T, bool>>(join(Expression.Body, right), parameter));
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
