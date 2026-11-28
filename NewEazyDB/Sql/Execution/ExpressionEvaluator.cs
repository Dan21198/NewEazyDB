using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Parsing;
using NewEazyDB.Sql.Rows;

namespace NewEazyDB.Sql.Execution;

/// <summary>
/// Evaluates WHERE expressions against a decoded row.
/// Phase 3 supports exactly one BinaryExpr (no AND/OR), with either
/// a ColumnRef on the left and a Literal on the right, or both literals.
/// </summary>
public static class ExpressionEvaluator
{
    public static bool Matches(Expr expr, Schema schema, Row row) => expr switch
    {
        BinaryExpr b => EvaluateBinary(b, schema, row),
        _ => throw new InvalidOperationException($"Unsupported WHERE expression: {expr.GetType().Name}"),
    };

    private static bool EvaluateBinary(BinaryExpr b, Schema schema, Row row)
    {
        var left = ResolveOperand(b.Left, schema, row);
        var right = ResolveOperand(b.Right, schema, row);

        if (left is null || right is null)
            throw new InvalidOperationException("Comparison with null is not supported (Phase 3 has no NULLs).");

        return b.Op switch
        {
            ComparisonOp.Eq   => Compare(left, right) == 0,
            ComparisonOp.NotEq => Compare(left, right) != 0,
            ComparisonOp.Lt   => Compare(left, right) <  0,
            ComparisonOp.Gt   => Compare(left, right) >  0,
            ComparisonOp.LtEq => Compare(left, right) <= 0,
            ComparisonOp.GtEq => Compare(left, right) >= 0,
            _ => throw new InvalidOperationException($"Unknown operator: {b.Op}"),
        };
    }

    private static object ResolveOperand(Expr expr, Schema schema, Row row) => expr switch
    {
        Literal lit => lit.Value,
        ColumnRef col => ResolveColumn(col.Name, schema, row),
        _ => throw new InvalidOperationException($"Unsupported operand: {expr.GetType().Name}"),
    };

    private static object ResolveColumn(string name, Schema schema, Row row)
    {
        var idx = schema.IndexOf(name);
        return idx < 0 ? throw new InvalidOperationException($"Column '{name}' does not exist in table schema.") : row[idx];
    }

    private static int Compare(object left, object right)
    {
        // Both must be the same "comparison family". We allow int/long mixing,
        // but reject other mismatches (e.g. int vs string).
        if (IsInteger(left) && IsInteger(right))
            return Convert.ToInt64(left).CompareTo(Convert.ToInt64(right));
        return left switch
        {
            string ls when right is string rs => string.CompareOrdinal(ls, rs),
            bool lb when right is bool rb => lb.CompareTo(rb),
            _ => throw new InvalidOperationException(
                $"Cannot compare {left.GetType().Name} with {right.GetType().Name}.")
        };
    }

    private static bool IsInteger(object v) => v is int or long;
}