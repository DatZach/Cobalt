using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Compiler.Lexer;

namespace Compiler.CodeGeneration.Artifacts
{
    internal sealed class DebugSymbols
    {

    }

    internal sealed record DebugSymbol(string Name, object Value);

    internal interface IDebugSymbolProvider // TODO "IDebugMetadataProvider"?
    {
        IEnumerable<ISymbol> Symbols { get; } // TODO Fix this signature, should not box...
    }

    internal sealed class DebugSymbolMetadata
    {
        /*
         * Description
         * @param
         * @return
         * @deprecated
         * @ignore
         */

        public string? Description { get; init; }

        public IReadOnlyDictionary<string, string>? Parameters { get; init; }

        public string? Return { get; init; }

        public bool IsDeprecated { get; init; }

        public bool Ignore { get; init; }

        public Token StartToken { get; init; } // TODO Not the right place for this

        public Token EndToken { get; init; }
    }
}
