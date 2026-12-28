using Compiler.Lexer;
using Compiler.Ast.Expressions;
using Compiler.Ast.Expressions.Statements;
using Compiler.CodeGeneration.Artifacts;

namespace Compiler.Ast.Parselets
{
    internal sealed class FunctionDeclParselet : IPrefixExpressionParselet
    {
        public Expression Parse(Parser parser, Token token)
        {
            IReadOnlyList<FunctionDeclStatement.Parameter> parameters;
            IReadOnlyList<TypeName> generics;

            var metaComment = parser.LastSeenMetaComment;

            var name = parser.MatchAndTakeToken(TokenType.Identifier)?.Value;

            if (parser.Match(TokenType.Generic))
            {
                var lGenerics = new List<TypeName>();
                TypeName? generic;
                while (parser.MatchAndTakeToken(TokenType.Generic) != null)
                    lGenerics.Add(TypeName.FromIdentifier(parser.Take(TokenType.Identifier).Value));
                generics = lGenerics;
            }
            else
                generics = Array.Empty<TypeName>();

            var @operator = parser.MatchAndTakeToken(TokenType.Comma) != null ? parser.Take() : null;
            if (@operator != null && !Function.IsLegalOperatorAlias(@operator))
                parser.Messages.Add(Message.IllegalOperatorDeclaration, @operator, @operator.ToString());

            parser.Take(TokenType.LeftParen);
            if (!parser.Match(TokenType.RightParen))
            {
                var hasSpread = false;
                var lParameters = new List<FunctionDeclStatement.Parameter>(4);
                while (!parser.Match(TokenType.RightParen))
                {
                    var isSpread = parser.MatchAndTakeToken(TokenType.Spread) != null;
                    var paramType = parser.ParseTypeName();
                    var paramName = parser.Take(TokenType.Identifier);
                    var paramDefault = parser.MatchAndTakeToken(TokenType.Assign) != null
                                     ? parser.ParseExpression()
                                     : null;

                    parser.MatchAndTakeToken(TokenType.Comma);

                    if (isSpread && hasSpread)
                        parser.Messages.Add(Message.ExcessiveSpreadParameters, paramName);

                    hasSpread = hasSpread || isSpread;

                    lParameters.Add(new FunctionDeclStatement.Parameter(paramName.Value, paramType, isSpread, paramDefault));
                }

                parameters = lParameters;
            }
            else
                parameters = Array.Empty<FunctionDeclStatement.Parameter>();

            parser.Take(TokenType.RightParen);

            var returnTypeName = !parser.Match(TokenType.Comma) && !parser.Match(TokenType.FatArrow) &&
                                 !parser.Match(TokenType.LeftBrace)
                               ? parser.ParseTypeName()
                               : null;

            CallingConvention callingConvention;
            if (parser.MatchAndTakeToken(TokenType.Comma) != null)
            {
                if (parser.MatchAndTakeToken(TokenType.CCall) != null)
                    callingConvention = CallingConvention.CCall;
                else if (parser.MatchAndTakeToken(TokenType.StdCall) != null)
                    callingConvention = CallingConvention.StdCall;
                else if (parser.MatchAndTakeToken(TokenType.NakedCall) != null)
                    callingConvention = CallingConvention.NakedCall;
                else
                {
                    var missingToken = parser.Take();
                    parser.Messages.Add(Message.UnexpectedToken2, missingToken, "calling convention", missingToken);
                    callingConvention = CallingConvention.Default;
                }
            }
            else
                callingConvention = CallingConvention.Default;

            Token? fatArrowToken;
            Expression? body;
            if (parser.Match(TokenType.LeftBrace))
                body = parser.ParseBlock(true);
            else if ((fatArrowToken = parser.MatchAndTakeToken(TokenType.FatArrow)) != null)
            {
                body = new ReturnStatement(
                    fatArrowToken,
                    parser.ParseStatement(false)
                );
            }
            else
                body = null;

            return new FunctionDeclStatement(
                token,
                name,
                generics,
                @operator,
                parameters,
                body,
                returnTypeName,
                callingConvention,
                metaComment
            );
        }
    }
}