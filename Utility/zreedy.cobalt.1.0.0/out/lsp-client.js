"use strict";
var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", { value: true });
exports.activate = activate;
exports.deactivate = deactivate;
const path = __importStar(require("path"));
const vscode = __importStar(require("vscode"));
const node_1 = require("vscode-languageclient/node");
let client;
let outputChannel;
async function activate(context) {
    outputChannel = outputChannel || vscode.window.createOutputChannel("Cobalt Language Server");
    const config = vscode.workspace.getConfiguration("cobalt");
    const serverDirectory = config.get("toolchainDirectory");
    if (serverDirectory == null) {
        return vscode.window.showErrorMessage("Cobalt Toolchain Directory not specified")
            .then(_ => undefined);
    }
    const pipeName = config.lspPipeName || crypto.randomUUID();
    const serverPath = path.join(serverDirectory, 'Compiler.exe');
    const serverOptions = {
        command: serverPath,
        transport: node_1.TransportKind.stdio,
        args: ["--language-server=" + pipeName],
        options: {
            cwd: serverDirectory
        }
    };
    const clientOptions = {
        outputChannel: outputChannel,
        documentSelector: [{ scheme: 'file', language: 'cob' }],
        synchronize: {
            fileEvents: vscode.workspace.createFileSystemWatcher('**/.clientrc'),
            configurationSection: 'cobalt'
        }
    };
    client = new node_1.LanguageClient('cobServer', 'Cobalt Language Server', serverOptions, clientOptions);
    client.start();
    context.subscriptions.push(client);
}
function deactivate() {
    if (!client)
        return undefined;
    return client.stop();
}
//# sourceMappingURL=lsp-client.js.map