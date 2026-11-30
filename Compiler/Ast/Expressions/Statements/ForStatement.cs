using Compiler.Ast.Visitors;
using Compiler.Lexer;
using System.Diagnostics;

namespace Compiler.Ast.Expressions.Statements
{
    internal sealed class ForStatement : Expression
    {
        public string ValueIdentifier { get; }

        public string? KeyIdentifier { get; }

        public Expression Enumerable { get; }

        public Expression? Generator { get; }

        public Expression? Conditional { get; }

        public bool IsContinue { get; }

        public Token? Tag { get; }

        public Expression Body { get; }

        public ForStatement(
            Token token,
            string valueIdentifier,
            string? keyIdentifier,
            Expression enumerable,
            Expression? generator,
            Expression? conditional,
            bool isContinue,
            Token? tag,
            Expression body
        )
            : base(token)
        {
            ValueIdentifier = valueIdentifier;
            KeyIdentifier = keyIdentifier;
            Enumerable = enumerable;
            Generator = generator;
            Conditional = conditional;
            IsContinue = isContinue;
            Tag = tag;
            Body = body;
        }

        [DebuggerStepThrough]
        public override T Accept<T>(IExpressionVisitor<T> visitor)
        {
            return visitor.Visit(this);
        }
    }
}
