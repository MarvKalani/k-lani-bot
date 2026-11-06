// The npm launcher's decisions without starting a binary: which package carries the binary, where a node lives, which options
// setup accepts, the exact documented init and MCP arguments, and what a Linux desktop is missing.

import assert from 'node:assert/strict';
import test from 'node:test';
import {
  binaryName, initArguments, linuxDesktopProblems, mcpArguments, mcpRegistration, parseCommand, parseSetupOptions, platformPackage,
  serveArguments, storagePaths, unsupportedPlatformMessage,
} from './lib/cli.mjs';

test('each published platform has its binary package and name', () => {
  assert.equal(platformPackage('linux', 'x64'), '@k-lani/bot-linux-x64');
  assert.equal(platformPackage('win32', 'x64'), '@k-lani/bot-win32-x64');
  assert.equal(platformPackage('darwin', 'arm64'), null);
  assert.equal(binaryName('win32'), 'k-lani-bot-node.exe');
  assert.equal(binaryName('linux'), 'k-lani-bot-node');
  assert.match(unsupportedPlatformMessage('darwin', 'arm64'), /app bundle/);
});

test('a Linux node lives in the XDG data folder, a Windows node in local application data', () => {
  const linux = storagePaths('linux', {}, '/home/user');
  assert.equal(linux.state, '/home/user/.local/share/k-lani-bot/nodes/local');
  assert.equal(linux.registry, '/home/user/.local/share/k-lani-bot/nodes/local/nodes.json');
  assert.equal(storagePaths('linux', { XDG_DATA_HOME: '/data' }, '/home/user').cartridges, '/data/k-lani-bot/cartridges');
  const windows = storagePaths('win32', { LOCALAPPDATA: 'C:\\Users\\user\\AppData\\Local' }, 'C:\\Users\\user');
  assert.equal(windows.nodeConfig, 'C:\\Users\\user\\AppData\\Local\\k-lani-bot\\nodes\\local\\node.json');
  assert.equal(windows.workspace, 'C:\\Users\\user\\k-lani-bot-work');
});

test('setup takes a port and the explicit backup choice and refuses anything else', () => {
  assert.deepEqual(parseSetupOptions([]).options, { port: 5443, backupRequirementOff: false });
  assert.equal(parseSetupOptions(['--port', '5600']).options.port, 5600);
  assert.equal(parseSetupOptions(['--backup-requirement', 'off']).options.backupRequirementOff, true);
  assert.notEqual(parseSetupOptions(['--backup-requirement', 'maybe']).error, null);
  assert.notEqual(parseSetupOptions(['--port', '70000']).error, null);
  assert.notEqual(parseSetupOptions(['--scopes', 'all']).error, null);
});

test('init uses the documented defaults and turns the backup requirement off only when asked', () => {
  const paths = storagePaths('linux', {}, '/home/user');
  const defaults = initArguments(paths, { port: 5443, backupRequirementOff: false });
  assert.deepEqual(defaults.slice(0, 2), ['--init', '--node']);
  assert.ok(defaults.join(' ').includes('--bind 127.0.0.1 --port 5443 --scopes observe,ui,clipboard --ui-guard desktop'));
  assert.ok(defaults.join(' ').includes('--consent-mode ask'));
  assert.ok(!defaults.includes('--backup-requirement'));
  assert.deepEqual(initArguments(paths, { port: 5443, backupRequirementOff: true }).slice(-2), ['--backup-requirement', 'off']);
});

test('node and MCP start with the paths setup created', () => {
  const paths = storagePaths('linux', {}, '/home/user');
  assert.deepEqual(serveArguments(paths), ['--serve', '--config', paths.nodeConfig]);
  const mcp = mcpArguments(paths);
  assert.deepEqual(mcp.slice(0, 3), ['--mcp', '--ui-profile', 'compact']);
  assert.equal(mcp[mcp.indexOf('--nodes') + 1], paths.registry);
  assert.equal(mcp[mcp.indexOf('--learning-root') + 1], paths.learning);
});

test('the MCP registration calls the binary directly and quotes paths with spaces', () => {
  const paths = storagePaths('win32', { LOCALAPPDATA: 'D:\\App Data\\Local' }, 'C:\\Users\\user');
  const registration = mcpRegistration('C:\\npm\\k-lani-bot-node.exe', paths);
  assert.ok(registration.claudeCommand.startsWith('claude mcp add k-lani-bot -- C:\\npm\\k-lani-bot-node.exe --mcp'));
  assert.ok(registration.claudeCommand.includes('"D:\\App Data\\Local\\k-lani-bot\\learning"'));
  assert.equal(registration.json.mcpServers['k-lani-bot'].command, 'C:\\npm\\k-lani-bot-node.exe');
});

test('a Wayland session and missing tools are named before the node is started', () => {
  const problems = linuxDesktopProblems({ XDG_SESSION_TYPE: 'wayland' }, tool => tool !== 'scrot');
  assert.equal(problems.length, 2);
  assert.match(problems[0], /Wayland/);
  assert.match(problems[1], /scrot/);
  assert.deepEqual(linuxDesktopProblems({ DISPLAY: ':0' }, () => true), []);
});

test('the launcher keeps setup, node, mcp and help and passes everything else to the binary', () => {
  assert.equal(parseCommand(['setup', '--port', '5600']).command, 'setup');
  assert.deepEqual(parseCommand(['node']).rest, []);
  assert.equal(parseCommand([]).command, 'help');
  assert.deepEqual(parseCommand(['--init', '--node', 'x']), { command: 'passthrough', rest: ['--init', '--node', 'x'] });
});
