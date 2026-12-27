using System.Diagnostics;
using Compiler.Ast.Expressions;
using Compiler.Lexer;

namespace Compiler.CodeGeneration.Artifacts
{
    [DebuggerDisplay("Module '{Name}'")]
    internal sealed class Module : IScopeContext, ISymbol, IDebugSymbolProvider
    {
        public string Name { get; }

        public IScopeContext? Parent { get; }

        public Function InitializerFunction { get; }

        public bool IsRoot => Parent == null;

        IEnumerable<ISymbol> IDebugSymbolProvider.Symbols
        {
            get
            {
                foreach (var x in modules) yield return x;
                foreach (var x in recordTypes) yield return x;
                foreach (var x in distinctTypes) yield return x;
                foreach (var x in functions) yield return x;
                foreach (var x in globals) yield return x;
            }
        }

        public DebugSymbolMetadata? Metadata { get; private set; }

        private readonly List<Module> modules;
        private readonly List<RecordType> recordTypes;
        private readonly List<CobType> distinctTypes;
        private readonly List<Function> functions;
        private readonly List<Global> globals;
        private readonly Compiler compiler;

        public Module(string? name, IScopeContext? parent, Compiler compiler)
        {
            Name = name ?? "$Root";
            Parent = parent;
            this.compiler = compiler;

            modules = new List<Module>();
            //traitTypes = new List<TraitType>();
            recordTypes = new List<RecordType>();
            distinctTypes = new List<CobType>();
            functions = new List<Function>();
            globals = new List<Global>();

            InitializerFunction = AllocateFunction(
                "$Initializer",
                CallingConvention.Default
            );
        }

        public Module? FindModule(string? name)
        {
            return modules.FirstOrDefault(x => x.Name == name);
        }

        public Module FindOrAllocateModule(string? name)
        {
            var module = modules.FirstOrDefault(x => x.Name == name);
            if (module != null)
                return module;

            module = new Module(name, this, compiler);
            modules.Add(module);
            compiler.Modules.Add(module);

            return module;
        }

        //public TraitType? AllocateTraitType(string name)
        //{
        //    var traitType = new TraitType(name, this, compiler);
        //    traitTypes.Add(traitType);
        //    compiler.TraitTypes.Add(traitType);

        //    return traitType;
        //}

        //public TraitType? FindTraitType(string name)
        //{
        //    return traitTypes.FirstOrDefault(x => x.Name == name);
        //}

        // TODO This needs to be removed, all type declarations are now done as distinct types
        public RecordType AllocateRecordType(string name, eRecordType type)
        {
            var recordType = new RecordType(name, type, this, compiler);
            recordTypes.Add(recordType);
            compiler.RecordTypes.Add(recordType);

            return recordType;
        }

        public RecordType? FindRecordType(string name)
        {
            return recordTypes.FirstOrDefault(x => x.Name == name);
        }

        // TODO Find a better name...
        public CobType AllocateDistinctType(string name, CobType superType, object? tag, Expression? refinement)
        {
            // TODO EHh?? Probably not strictly correct
            var subType = new CobType(
                eCobType.Distinct,
                name: name,
                parent: superType,
                tag: tag,
                refinement: refinement
            );
            distinctTypes.Add(subType);
            compiler.Types.Add(subType);

            if (superType.TagRecord != null && superType.TagRecord.IsAnonymous && superType.TagRecord.Alias == null)
                superType.TagRecord.Alias = name;// + '\'';

            return subType;
        }

        public CobType? FindDistinctType(string name)
        {
            return distinctTypes.FirstOrDefault(x => x.Name == name);
        }

        // TODO Probably refactor callingConvention too
        public Function AllocateFunction(
            string name,
            CallingConvention callingConvention
        ) {
            var function = new Function(name, this, compiler, callingConvention, false);

            functions.Add(function);
            compiler.Functions.Add(function);

            return function;
        }

        public Function? FindFunction(string name)
        {
            return functions.FirstOrDefault(x => x.Name == name);
        }

        public FunctionCandidates? FindFunctionCandidates(string name)
        {
            var candidates = functions.Where(x => x.Name == name).ToList();
            return candidates.Count > 0
                ? new FunctionCandidates(candidates)
                : null;
        }

        public FunctionCandidates? FindOperatorAlias(string name)
        {
            var candidates = functions.Where(x => x.Operator != null && $"$op_{x.Operator.Type}" == name).ToList();
            return candidates.Count > 0
                ? new FunctionCandidates(candidates)
                : null;
        }

        public Global AllocateGlobal(string name, CobType type, bool mutable)
        {
            var global = new Global(this, name, type);
            globals.Add(global);
            compiler.Globals.Add(global);

            return global;
        }

        public Global? FindGlobal(string name)
        {
            return globals.FirstOrDefault(x => x.Name == name);
        }

        // TODO FindExplicitSymbol
        public ISymbol? FindSymbol(string name)
        {
            // TYPES
            CobType? type;
            if ((type = CobType.FromTypeName(TypeName.FromIdentifier(name), this)) != null)
                return type;

            // GLOBAL
            Global? global;
            if ((global = FindGlobal(name)) != null)
                return global;

            // FUNCTION
            FunctionCandidates? function;
            if ((function = FindFunctionCandidates(name)) != null)
                return function;

            // OPERATOR ALIAS
            FunctionCandidates? @operator;
            if ((@operator = FindOperatorAlias(name)) != null)
                return @operator;

            // MODULES
            Module? module;
            if ((module = FindModule(name)) != null)
                return module;

            // RECORD TYPES
            RecordType? tupleType;
            if ((tupleType = FindRecordType(name)) != null)
                return tupleType;

            return null;
        }

        //public ISymbol? FindImplicitSymbol(eCobType containerType, IReadOnlyList<CobType> fieldTypes)
        //{
        //    if (containerType == eCobType.Tuple)
        //    {
        //        return recordTypes.FirstOrDefault(
        //            x => x.Type == eRecordType.Tuple
        //              && x.IsFieldSignatureMatch(fieldTypes)
        //        );
        //    }
            
        //    return null;
        //}

        public Storage? EmitGetForSymbol(ISymbol symbol)
        {
            // TYPES
            if (symbol is CobType cobType)
            {
                return new Storage(
                    cobType,
                    cobType.ToOperand(compiler.Artifact)
                );
            }

            // GLOBAL
            if (symbol is Global global)
            {
                var idx = compiler.Globals.IndexOf(global);
                var type = compiler.Globals[idx];
                return new Storage(
                    type.Type,
                    Operand.Global(idx)
                );
            }

            // FUNCTION
            if (symbol is Function function)
            {
                var idx = compiler.Functions.IndexOf(function);
                return new Storage(
                    new CobType(eCobType.Function, tag: compiler.Functions[idx]),
                    Operand.Function(idx)
                );
            }

            // FUNCTION CANDIDATES
            if (symbol is FunctionCandidates candidates)
            {
                return new Storage(
                    new CobType(eCobType.Function, tag: candidates),
                    Operand.None
                );
            }

            // MODULES
            if (symbol is Module module)
            {
                return new Storage(
                    new CobType(eCobType.Module, tag: module),
                    Operand.None
                );
            }

            // RECORD TYPES
            //if (symbol is RecordType recordType)
            //{
            //    return new Storage(
            //        recordType.ThisType,
            //        recordType.ThisType.ToOperand(compiler.Artifact)
            //    );
            //}

            return null;
        }

        public bool EmitSetForSymbol(ISymbol symbol)
        {
            if (symbol is Global global)
            {
                var idx = compiler.Globals.IndexOf(global);
                compiler.CurrentFunction.Body.Emit(
                    Opcode.Move,
                    Operand.Global(idx),
                    compiler.AssignmentRHS.Operand
                );
                return true;
            }

            return false;
        }

        CobType ISymbol.Type => CobType.None;

        bool ISymbol.Mutable => false;

        public bool IsVisibleTo(IScopeContext? context) => Compiler.IsSymbolVisible(context, Parent, Name);

        public void AttachDebugMetadata(Expression expression)
        {
            Metadata = new() // TODO Rename to "DebugMetadata"?
            {
                Description = "Test description!",
                Parameters = new Dictionary<string, string>
                {
                    ["foo"] = "Some description about `foo`",
                    ["bar"] = "Some description about `bar`"
                },
                Return = "Some description of the return value",
                IsDeprecated = true,
                Ignore = false,
                StartToken = expression.StartToken,
                EndToken = expression.EndToken
            };
        }
    }
}