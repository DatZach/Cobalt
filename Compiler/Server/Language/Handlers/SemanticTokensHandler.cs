using Compiler.Ast;
using Compiler.Ast.Expressions;
using Compiler.Ast.Expressions.Statements;
using Compiler.Ast.Visitors;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Lexer;
using Compiler.Server.Language.Services;
using Compiler.Utility;
using OmniSharp.Extensions.DebugAdapter.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class SemanticTokensHandler : SemanticTokensHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public SemanticTokensHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        protected override Task Tokenize(SemanticTokensBuilder builder, ITextDocumentIdentifierParams identifier, CancellationToken cancellationToken)
        {
            Range? range;
            if (identifier is SemanticTokensRangeParams rangeParams)
            {
                range = new Range
                {
                    Start = rangeParams.Range.Start with { },
                    End = rangeParams.Range.End with { }
                };
            }
            else
                range = null;

            // RESOLVE WORKSPACE
            var workspace = compilerService.ResolveWorkspaceForDocumentUri(identifier.TextDocument.Uri);
            if (workspace == null || workspace.Artifact == null)
                return Task.CompletedTask;

            try
            {
                var sourceFilePath = identifier.TextDocument.Uri.GetFileSystemPath();

                var messages = new MessageCollection();
                var source = FileSystem.ReadAllText(sourceFilePath);
                var tokens = Tokenizer.Tokenize(source, sourceFilePath, messages);
                var ast = Parser.Parse(tokens, messages);
                var visitor = new SemanticTokensVisitor(builder, range, workspace.Artifact);

                ast.Accept(visitor);

                builder.Commit();
            }
            catch
            {
                builder.Commit();
            }

            //builder.Push(80, 18, 5, SemanticTokenType.Class, Array.Empty<SemanticTokenModifier>());
            //builder.Push(80, 24, 8, SemanticTokenType.Function, Array.Empty<SemanticTokenModifier>());

            //builder.Push(83, 4, 6, SemanticTokenType.Namespace, Array.Empty<SemanticTokenModifier>());
            //builder.Push(83, 11, 7, SemanticTokenType.Function, Array.Empty<SemanticTokenModifier>());

            //builder.Push(83, 26, 7, SemanticTokenType.Variable, Array.Empty<SemanticTokenModifier>());
            
            //builder.Commit();

            return Task.CompletedTask;
        }

        protected override Task<SemanticTokensDocument> GetSemanticTokensDocument(ITextDocumentIdentifierParams @params, CancellationToken cancellationToken)
        {
            return Task.FromResult(new SemanticTokensDocument(
                facade.Client.ServerSettings.Capabilities.SemanticTokensProvider?.Legend ?? RegistrationOptions.Legend
            ));
        }

        protected override SemanticTokensRegistrationOptions CreateRegistrationOptions(
            SemanticTokensCapability capability,
            ClientCapabilities clientCapabilities
        )
        {
            return new SemanticTokensRegistrationOptions
            {
                DocumentSelector = new TextDocumentSelector(
                    new TextDocumentFilter { Pattern = CobLanguageServer.GlobPattern }
                ),
                Legend = new SemanticTokensLegend
                {
                    TokenModifiers = capability.TokenModifiers,
                    TokenTypes = capability.TokenTypes
                },
                Full = new SemanticTokensCapabilityRequestFull { Delta = true },
                Range = true,
                WorkDoneProgress = false
            };
        }

        internal sealed class SemanticTokensVisitor : IExpressionVisitor<Unit>
        {
            private static readonly SemanticTokenModifier[] NoModifiers = Array.Empty<SemanticTokenModifier>();

            private readonly SemanticTokensBuilder builder;
            private readonly Range? range;
            private readonly Artifact artifact;

            public SemanticTokensVisitor(SemanticTokensBuilder builder, Range? range, Artifact artifact)
            {
                this.builder = builder;
                this.range = range;
                this.artifact = artifact;
            }

            public Unit Visit(ScriptExpression expression)
            {
                foreach (var expr in expression.Expressions)
                {
                    if (IsExpressionInRange(expr))
                        expr.Accept(this);
                }

                return Unit.Value;
            }

            public Unit Visit(ImportStatement expression)
            {
                return Unit.Value;
            }

            public Unit Visit(ExportStatement expression)
            {
                expression.FunctionExpression.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(ArtifactStatement expression)
            {
                return Unit.Value;
            }

            public Unit Visit(ModuleStatement expression)
            {
                // TODO expression.Name

                expression.Block?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(TypeDeclStatement expression)
            {
                Push(expression.SuperTypeName.Token, SemanticTokenType.Type);

                expression.RefinementExpression?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(EnumRefinementDeclStatement expression)
            {
                foreach (var member in expression.Members)
                {
                    // TODO
                }

                return Unit.Value;
            }

            public Unit Visit(ErrorStatement expression)
            {
                foreach (var x in expression.Members)
                {
                    // TODO
                }

                return Unit.Value;
            }

            public Unit Visit(RecordStatement expression)
            {
                // TODO
                //foreach (var generic in expression.Generics)
                //    Push(generic.Token, SemanticTokenType.Type);Z

                foreach (var mixin in expression.Mixins)
                    Push(mixin.Token, SemanticTokenType.Type);

                // TODO
                //foreach (var constant in expression.Constants)
                //    constant.

                foreach (var field in expression.Fields)
                {
                    field.GetterExpression?.Accept(this);
                    field.SetterExpression?.Accept(this);
                }

                foreach (var function in expression.Functions)
                    function.Accept(this);
                
                foreach (var constructor in expression.Constructors)
                    constructor.Accept(this);

                foreach (var destructor in expression.Destructors)
                    destructor.Accept(this);

                expression.Indexer?.GetterExpression?.Accept(this);
                expression.Indexer?.SetterExpression?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(ConstructStatement expression)
            {
                foreach (var parameter in expression.Parameters)
                {
                    Push(parameter.TypeName.Token, SemanticTokenType.Parameter);
                    parameter.DefaultValue?.Accept(this);
                }

                expression.Body?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(DestructStatement expression)
            {
                foreach (var parameter in expression.Parameters)
                {
                    Push(parameter.TypeName.Token, SemanticTokenType.Parameter);
                    parameter.DefaultValue?.Accept(this);
                }

                Push(expression.ReturnTypeName?.Token, SemanticTokenType.Type);

                expression.Body?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(FunctionDeclStatement expression)
            {
                foreach (var generic in expression.Generics)
                    Push(generic.Token, SemanticTokenType.Type);

                foreach (var parameter in expression.Parameters)
                {
                    Push(parameter.TypeName.Token, SemanticTokenType.Parameter);
                    parameter.DefaultValue?.Accept(this);
                }

                Push(expression.ReturnTypeName?.Token, SemanticTokenType.Type);

                expression.Body?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(MixinDeclStatement expression)
            {
                // TODO
                return Unit.Value;
            }

            public Unit Visit(VariableDeclStatement expression)
            {
                foreach (var decl in expression.Declarations)
                {
                    if (decl is VariableDeclStatement.StandardDeclaration standardDeclaration)
                    {
                        // TODO Tokens for Name
                        standardDeclaration.Initializer.Accept(this);
                    }
                    else if (decl is VariableDeclStatement.DestructureDeclaration destructureDeclaration)
                    {
                        // TODO Tokens for Name
                        destructureDeclaration.Initializer.Accept(this);
                    }
                }

                return Unit.Value;
            }

            public Unit Visit(IfStatement expression)
            {
                expression.Initializer?.Accept(this);
                expression.Then.Accept(this);
                expression.Else?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(ForStatement expression)
            {
                expression.Enumerable.Accept(this);
                expression.Conditional?.Accept(this);
                expression.Generator?.Accept(this);
                expression.Body.Accept(this);
                
                return Unit.Value;
            }

            public Unit Visit(WhileStatement expression)
            {
                expression.Initializer?.Accept(this);
                expression.Conditional?.Accept(this);
                expression.Body.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(ContinueStatement expression)
            {
                return Unit.Value;
            }

            public Unit Visit(BreakStatement expression)
            {
                return Unit.Value;
            }

            public Unit Visit(DeferStatement expression)
            {
                expression.Body.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(ReturnStatement expression)
            {
                expression.Expression?.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(MachineStatement expression)
            {
                return Unit.Value;
            }

            public Unit Visit(BlockExpression expression)
            {
                foreach (var expr in expression.Expressions)
                {
                    if (IsExpressionInRange(expr))
                        expr.Accept(this);
                }

                return Unit.Value;
            }

            public Unit Visit(FatArrowStatement expression)
            {
                expression.Expression.Accept(this);
                
                return Unit.Value;
            }

            public Unit Visit(BinaryOperatorExpression expression)
            {
                expression.Left.Accept(this);
                expression.Right.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(PrefixOperatorExpression expression)
            {
                expression.Right.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(PostfixOperatorExpression expression)
            {
                expression.Left.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(PatternMatchExpression expression)
            {
                expression.Left.Accept(this);

                if (expression.RightSingle != null)
                {
                    Push(expression.RightSingle.TypeName?.Token, SemanticTokenType.Type);
                    expression.RightSingle.ValueExpression?.Accept(this);
                    expression.RightSingle.Right?.Accept(this);
                }
                else if (expression.RightMulti != null)
                {
                    foreach (var pattern in expression.RightMulti)
                    {
                        Push(pattern.TypeName?.Token, SemanticTokenType.Type);
                        pattern.ValueExpression?.Accept(this);
                        pattern.Right?.Accept(this);
                    }
                }

                return Unit.Value;
            }

            public Unit Visit(CallExpression expression)
            {
                expression.FunctionExpression.Accept(this);

                foreach (var expr in expression.Arguments)
                    expr.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(IdentifierExpression expression)
            {
                // TODO Implement this for real

                if (artifact.Imports.Any(x => x.SymbolName == expression.Value))
                    Push(expression.Token, SemanticTokenType.Function);
                else if (artifact.Modules.Any(x => x.Name == expression.Value))
                    Push(expression.Token, SemanticTokenType.Namespace);
                else if (artifact.RecordTypes.Any(x => x.Name == expression.Value))
                    Push(expression.Token, SemanticTokenType.Type);
                else if (artifact.Functions.Any(x => x.Name == expression.Value))
                {
                    var function = artifact.Functions.First(x => x.Name == expression.Value);
                    Push(
                        expression.Token,
                        SemanticTokenType.Function,
                        function.Metadata?.Comment?.IsDeprecated == true
                            ? new [] { SemanticTokenModifier.Deprecated }
                            : NoModifiers
                    );
                }
                else if (artifact.Globals.Any(x => x.Name == expression.Value))
                    Push(expression.Token, SemanticTokenType.Variable);
                else if (artifact.Types.Any(x => x.Name == expression.Value))
                    Push(expression.Token, SemanticTokenType.Type);

                return Unit.Value;
            }

            public Unit Visit(AheadOfTimeExpression expression)
            {
                expression.Expression.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(LensExpression expression)
            {
                Push(expression.ElementTypeName.Token, SemanticTokenType.Type);
                
                expression.Expression.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(IndexerExpression expression)
            {
                expression.Index.Accept(this);
                expression.Left.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(TupleLiteralExpression expression)
            {
                Push(expression.ExplicitTypeName?.Token, SemanticTokenType.Type);

                foreach (var expr in expression.Expressions)
                    expr.Accept(this);

                return Unit.Value;
            }

            public Unit Visit(StructLiteralExpression expression)
            {
                expression.StructTypeExpression.Accept(this);
                if (expression.Assignments != null)
                {
                    foreach (var assignment in expression.Assignments)
                    {
                        assignment.Left.Accept(this);
                        assignment.Right.Accept(this);
                    }
                }
                
                return Unit.Value;
            }

            public Unit Visit(ArrayLiteralExpression expression)
            {
                return Unit.Value;
            }

            public Unit Visit(NumberLiteralExpression expression)
            {
                return Unit.Value;
            }

            public Unit Visit(BooleanLiteralExpression expression)
            {
                return Unit.Value;
            }

            public Unit Visit(StringLiteralExpression expression)
            {
                return Unit.Value;
            }

            public Unit Visit(CharacterLiteralExpression expression)
            {
                return Unit.Value;
            }

            public Unit Visit(NilLiteralExpression expression)
            {
                return Unit.Value;
            }

            public Unit Visit(EmptyExpression expression)
            {
                return Unit.Value;
            }

            private void Push(Token? token, SemanticTokenType? tokenType, params SemanticTokenModifier[] tokenModifiers)
            {
                if (token == null || token.Value.Length == 0)
                    return;

                builder.Push(token.Line, token.Column, token.Value.Length, tokenType, tokenModifiers);
            }

            private bool IsExpressionInRange(Expression? expression)
            {
                if (expression == null || range == null)
                    return true;

                if (expression.StartToken.Line <= range.Start.Line && expression.EndToken.Line >= range.Start.Line)
                    return true;
                if (range.Start.Line <= expression.StartToken.Line && range.End.Line >= expression.EndToken.Line)
                    return true;

                return false;
            }
        }
    }
}