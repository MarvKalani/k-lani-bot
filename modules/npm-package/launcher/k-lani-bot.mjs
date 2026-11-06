#!/usr/bin/env node
// Use case: the command npm puts on the PATH. It runs the native binary of this platform's package, with standard input and
// output inherited so that an MCP client talks to the binary itself; the launcher never writes to standard output while the
// binary runs. setup prepares a local node once; node and mcp start it with the paths setup chose.

import { spawn, spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import {
  Usage, binaryName, initArguments, linuxDesktopProblems, mcpArguments, mcpRegistration, parseCommand, parseSetupOptions,
  platformPackage, serveArguments, storagePaths, unsupportedPlatformMessage,
} from '../lib/cli.mjs';

const require = createRequire(import.meta.url);
const PrivateDirectoryMode = 0o700;
const ForwardedSignals = ['SIGINT', 'SIGTERM', 'SIGHUP'];

function fail(message) {
  process.stderr.write(`k-lani-bot: ${message}\n`);
  process.exit(1);
}

function locateBinary() {
  const packageName = platformPackage(process.platform, process.arch);
  if (packageName === null) {
    fail(unsupportedPlatformMessage(process.platform, process.arch));
  }
  try {
    return require.resolve(`${packageName}/bin/${binaryName(process.platform)}`);
  } catch {
    fail(`The binary package ${packageName} is missing. Reinstall with: npm install -g k-lani-bot`);
  }
}

// Runs the binary as a child that owns the terminal or the MCP pipes, and leaves with its exit code.
function runBinary(binary, argumentsForBinary) {
  const child = spawn(binary, argumentsForBinary, { stdio: 'inherit' });
  for (const signal of ForwardedSignals) {
    process.on(signal, () => child.kill(signal));
  }
  child.on('error', error => fail(`Could not start ${binary}: ${error.message}`));
  child.on('exit', (code, signal) => process.exit(code ?? (signal ? 1 : 0)));
}

function hasTool(tool) {
  return spawnSync('sh', ['-c', `command -v ${tool}`], { stdio: 'ignore' }).status === 0;
}

function createPrivateDirectory(directory) {
  fs.mkdirSync(directory, { recursive: true, mode: PrivateDirectoryMode });
  if (process.platform !== 'win32') {
    fs.chmodSync(directory, PrivateDirectoryMode);
  }
}

function setup(binary, argv) {
  const { options, error } = parseSetupOptions(argv);
  if (error) {
    fail(error);
  }
  const paths = storagePaths(process.platform, process.env, os.homedir());
  if (fs.existsSync(paths.nodeConfig)) {
    process.stdout.write(`A node already exists in ${paths.state}; it was left unchanged.\n`);
  } else {
    const result = spawnSync(binary, initArguments(paths, options), { stdio: ['ignore', 'ignore', 'inherit'] });
    if (result.status !== 0) {
      fail('Node setup failed; the message above names the reason.');
    }
    process.stdout.write(`Created a local node in ${paths.state}.\n`);
  }
  createPrivateDirectory(paths.cartridges);
  createPrivateDirectory(paths.learning);
  printNextSteps(binary, paths, options);
}

function printNextSteps(binary, paths, options) {
  const registration = mcpRegistration(binary, paths);
  const problems = process.platform === 'linux' ? linuxDesktopProblems(process.env, hasTool) : [];
  const lines = [
    '',
    ...problems.map(problem => `Before you start: ${problem}`),
    '1. Start the node and keep it running:  k-lani-bot node',
    '2. Register the MCP server in Claude Code:',
    `   ${registration.claudeCommand}`,
    '   Other MCP clients (mcpServers configuration):',
    JSON.stringify(registration.json, null, 2).replace(/^/gm, '   '),
    '3. When your AI first connects, approve its session in the k-lani-bot tray or panel; until then nothing on the',
    '   desktop is touched. Then ask your AI to call ui_info and work in a program you choose.',
  ];
  if (!options.backupRequirementOff) {
    lines.push('', 'Changes need a current backup first (backup_required) until backup is configured; on a disposable '
      + 'test machine, the administrator can choose `k-lani-bot setup --backup-requirement off` for a new node.');
  }
  process.stdout.write(`${lines.join('\n')}\n`);
}

function requireNode(paths) {
  if (!fs.existsSync(paths.nodeConfig)) {
    fail('No local node yet. Run: k-lani-bot setup');
  }
}

const { command, rest } = parseCommand(process.argv.slice(2));
if (command === 'help') {
  process.stdout.write(`${Usage}\n`);
  process.exit(0);
}
const binary = locateBinary();
const paths = storagePaths(process.platform, process.env, os.homedir());
if (command === 'setup') {
  setup(binary, rest);
} else if (command === 'node') {
  requireNode(paths);
  runBinary(binary, [...serveArguments(paths), ...rest]);
} else if (command === 'mcp') {
  requireNode(paths);
  runBinary(binary, [...mcpArguments(paths), ...rest]);
} else {
  runBinary(binary, rest);
}
