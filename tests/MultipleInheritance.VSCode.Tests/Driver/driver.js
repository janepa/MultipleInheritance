// Runs inside Visual Studio Code, as the tests of an extension do, and carries out what VSCode.cs asks for. They talk
// through a named pipe, one JSON object per line. When the pipe is closed, Visual Studio Code ends.
const fs = require('fs');
const net = require('net');
const path = require('path');
const vscode = require('vscode');

exports.activate = () => { };

exports.run = async () => {
    const pipe = net.connect(fs.readFileSync(path.join(__dirname, 'pipe.txt'), 'utf8'));
    const send = message => pipe.write(JSON.stringify(message) + '\n');
    const ended = new Promise(resolve => pipe.on('close', resolve).on('error', resolve));

    // Tells the tests what the Problems panel shows, each time it changes.
    let last;
    const sendProblems = () => {
        const problems = vscode.languages.getDiagnostics().flatMap(([uri, diagnostics]) => diagnostics
            .filter(d => d.severity <= vscode.DiagnosticSeverity.Warning)
            .map(d => ({
                file: uri.fsPath,
                line: d.range.start.line + 1,
                isError: d.severity === vscode.DiagnosticSeverity.Error,
                id: String(typeof d.code === 'object' ? d.code.value : d.code),
            })));
        const text = JSON.stringify(problems);
        if (text !== last) {
            last = text;
            send({ problems });
        }
    };
    vscode.languages.onDidChangeDiagnostics(sendProblems);

    let received = '';
    pipe.setEncoding('utf8').on('data', async data => {
        received += data;
        for (let end; (end = received.indexOf('\n')) >= 0;) {
            const { id, method, args } = JSON.parse(received.slice(0, end));
            received = received.slice(end + 1);
            try {
                send({ id, result: await methods[method](...args) ?? null });
            } catch (e) {
                send({ id, error: String(e.stack ?? e) });
            }
        }
    });
    await ended;
};

const methods = {
    // The solution isn't loaded yet then.
    async start() {
        const extension = vscode.extensions.getExtension('ms-dotnettools.csharp');
        await extension.activate();
        return `Visual Studio Code ${vscode.version}, C# extension ${extension.packageJSON.version}`;
    },

    // Types text in place of other text, without saving. Returns the line number of the new text.
    async replace(file, replaced, text) {
        return (await replace(file, replaced, text)).start.line + 1;
    },

    // Types text in place of other text, and returns the completion list there: as soon as it has the item, or after a while.
    async complete(file, replaced, text, item) {
        const range = await replace(file, replaced, text);
        return await ask(
            async () => (await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', vscode.Uri.file(file), range.end))
                .items.map(i => typeof i.label === 'string' ? i.label : i.label.label),
            labels => labels.includes(item));
    },

    // Where Go to Definition goes from the last word of some text: the name of the file and the line.
    async goToDefinition(file, text) {
        const document = await vscode.workspace.openTextDocument(file);
        const position = document.positionAt(indexOf(document, text) + text.length - 1);
        const places = await ask(
            () => vscode.commands.executeCommand('vscode.executeDefinitionProvider', document.uri, position),
            found => found.length > 0);
        return await Promise.all(places.map(async place => {
            const target = await vscode.workspace.openTextDocument(place.uri ?? place.targetUri);
            return [path.basename(target.fileName), target.lineAt((place.range ?? place.targetRange).start.line).text.trim()];
        }));
    },

    // Takes back all changes that aren't saved.
    async revert(file) {
        await vscode.window.showTextDocument(await vscode.workspace.openTextDocument(file));
        await vscode.commands.executeCommand('workbench.action.files.revert');
    },
};

function indexOf(document, text) {
    const index = document.getText().indexOf(text);
    if (index < 0) {
        throw new Error(`'${text}' is not in '${document.fileName}'.`);
    }

    return index;
}

async function replace(file, replaced, text) {
    const document = await vscode.workspace.openTextDocument(file);
    const editor = await vscode.window.showTextDocument(document);
    const index = indexOf(document, replaced);
    await editor.edit(edit => edit.replace(new vscode.Range(document.positionAt(index), document.positionAt(index + replaced.length)), text));
    return new vscode.Range(document.positionAt(index), document.positionAt(index + text.length));
}

// Asks the language server until the answer is right: it may not have looked at the code yet. Gives up after a minute.
async function ask(question, isRight) {
    for (const start = Date.now(); ;) {
        const answer = await question();
        if (isRight(answer) || Date.now() - start > 60000) {
            return answer;
        }

        await new Promise(resolve => setTimeout(resolve, 100));
    }
}
