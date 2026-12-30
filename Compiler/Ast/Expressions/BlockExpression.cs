using Compiler.Lexer;
using Compiler.Ast.Visitors;
using System.Diagnostics;

namespace Compiler.Ast.Expressions
{
    internal sealed class BlockExpression : Expression
    {
        public IReadOnlyList<Expression> Expressions { get; }

        public override Token EndToken { get; }

        public BlockExpression(Token startToken, Token endToken, IReadOnlyList<Expression> expressions)
            : base(startToken)
        {
            EndToken = endToken;
            Expressions = expressions;
        }

        [DebuggerStepThrough]
        public override T Accept<T>(IExpressionVisitor<T> visitor)
        {
            return visitor.Visit(this);
        }
    }
}
