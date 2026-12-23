import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const [action = 'check', location, ...extra] = process.argv.slice(2);
if (!['check', 'apply', 'revert'].includes(action) || !location || extra.length)
    throw Error('Usage: node scripts/daemon-patch.mjs check|apply|revert <claudexor package directory>');

const root = resolve(location);
const version = '3.22.0';
const bundle = fileURLToPath(new URL('../patches/claudexor-' + version, import.meta.url));
const json = file => JSON.parse(readFileSync(file, 'utf8'));
const hash = data => createHash('sha256').update(data).digest('hex');
const pkg = json(join(root, 'package.json'));
if (pkg.name !== 'claudexor' || pkg.version !== version) throw Error('Expected claudexor@' + version);
const files = Object.entries(json(bundle + '.json')).map(([path, hashes]) => {
    if (!/^node_modules\/@claudexor\/[\w-]+\/dist\/[\w-]+\.js$/.test(path)) throw Error('Unexpected path');
    const target = join(root, path);
    if (json(join(dirname(target), '../package.json')).version !== version) throw Error('Wrong version: ' + path);
    const original = readFileSync(target);
    const state = Object.keys(hashes).find(key => hashes[key] === hash(original));
    if (!state) throw Error('Unrecognized file, refusing to overwrite: ' + target);
    return { path, target, original, hashes, state };
});
if (new Set(files.map(f => f.state)).size !== 1) throw Error('Mixed installation. Reinstall claudexor@' + version);
const desired = action === 'apply' ? 'patched' : 'stock';
console.log(root, version, files[0].state);
if (action === 'check' || files[0].state === desired) process.exit(0);

// Only patch temporary copies. Verify all outputs before touching the installation.
const stage = mkdtempSync(join(tmpdir(), 'claudexor-patch-'));
try {
    for (const file of files) {
        file.copy = join(stage, file.path);
        mkdirSync(dirname(file.copy), { recursive: true });
        writeFileSync(file.copy, file.original);
    }
    const flags = action === 'revert' ? ['--reverse'] : [];
    execFileSync('git', ['apply', '--no-index', ...flags, bundle + '.patch'], { cwd: stage });
    for (const file of files) {
        file.output = readFileSync(file.copy);
        if (hash(file.output) !== file.hashes[desired]) throw Error('Patch verification failed: ' + file.path);
        execFileSync(process.execPath, ['--input-type=module', '--check'], { input: file.output });
    }
    const changed = [];
    try {
        for (const file of files) {
            if (!readFileSync(file.target).equals(file.original)) throw Error('Installation changed: ' + file.path);
            changed.push(file);
            writeFileSync(file.target, file.output);
            if (!readFileSync(file.target).equals(file.output)) throw Error('Write failed: ' + file.path);
        }
    } catch (error) {
        for (const file of changed.reverse()) writeFileSync(file.target, file.original);
        throw error;
    }
    console.log('Verified all four files:', desired);
} finally {
    rmSync(stage, { recursive: true, force: true });
}
