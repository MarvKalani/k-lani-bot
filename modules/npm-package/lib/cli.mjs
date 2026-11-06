// Use case: `npm install -g k-lani-bot` puts this launcher on the PATH. It finds the native k-lani-bot-node binary that npm
// installed for this platform, sets up a local node with the documented defaults, starts it, and tells the person how to
// register the MCP server. Everything else is passed to the binary unchanged. Pure helpers here, process work in bin/.

import path from 'node:path';

// Scoped, because npm's spam detection rejects unscoped names that end in a platform suffix.
export const PlatformPackages = {
  'linux-x64': '@k-lani/bot-linux-x64',
  'win32-x64': '@k-lani/bot-win32-x64',
};

export const DefaultPort = 5443;
export const NodeName = 'local';
export const LinuxDesktopTools = ['xdotool', 'wmctrl', 'scrot', 'xclip'];

export function binaryName(platform) {
  return platform === 'win32' ? 'k-lani-bot-node.exe' : 'k-lani-bot-node';
}

// The package that carries the binary for this platform, or null where npm ships none.
export function platformPackage(platform, arch) {
  return PlatformPackages[`${platform}-${arch}`] ?? null;
}

export function unsupportedPlatformMessage(platform, arch) {
  if (platform === 'darwin') {
    return 'k-lani-bot on macOS runs as a signed app bundle that needs Accessibility and Screen Recording permissions; '
      + 'the npm package does not ship it. See docs/GETTING-STARTED.md for the macOS build.';
  }
  return `No k-lani-bot binary is published for ${platform}-${arch}. Supported: ${Object.keys(PlatformPackages).join(', ')}.`;
}

// Where the node, its private registry and the gateway's libraries live, following each platform's per-user data folder.
export function storagePaths(platform, env, home) {
  const base = platform === 'win32'
    ? path.win32.join(env.LOCALAPPDATA ?? path.win32.join(home, 'AppData', 'Local'), 'k-lani-bot')
    : path.posix.join(env.XDG_DATA_HOME ?? path.posix.join(home, '.local', 'share'), 'k-lani-bot');
  const join = platform === 'win32' ? path.win32.join : path.posix.join;
  const state = join(base, 'nodes', NodeName);

  return {
    base,
    state,
    nodeConfig: join(state, 'node.json'),
    registry: join(state, 'nodes.json'),
    cartridges: join(base, 'cartridges'),
    learning: join(base, 'learning'),
    workspace: join(home, 'k-lani-bot-work'),
  };
}

// The options setup understands; anything else is refused so that a typo never changes the node's policy silently.
export function parseSetupOptions(argv) {
  const options = { port: DefaultPort, backupRequirementOff: false };
  for (let index = 0; index < argv.length; index++) {
    const option = argv[index];
    const value = argv[index + 1];
    if (option === '--port' && /^\d+$/.test(value ?? '') && Number(value) > 0 && Number(value) < 65536) {
      options.port = Number(value);
      index++;
    } else if (option === '--backup-requirement' && value === 'off') {
      options.backupRequirementOff = true;
      index++;
    } else {
      return { options, error: `Unknown setup option ${option}. Use --port <number> or --backup-requirement off.` };
    }
  }
  return { options, error: null };
}

// The documented first setup: local loopback node, desktop observation, UI input and clipboard, with consent per session.
export function initArguments(paths, options) {
  const initialize = [
    '--init', '--node', NodeName, '--state', paths.state, '--workspace', paths.workspace,
    '--bind', '127.0.0.1', '--port', String(options.port), '--scopes', 'observe,ui,clipboard',
    '--ui-guard', 'desktop', '--consent-mode', 'ask', '--ui-language', 'en',
  ];
  return options.backupRequirementOff ? [...initialize, '--backup-requirement', 'off'] : initialize;
}

export function serveArguments(paths) {
  return ['--serve', '--config', paths.nodeConfig];
}

export function mcpArguments(paths) {
  return [
    '--mcp', '--ui-profile', 'compact', '--nodes', paths.registry, '--default-node', NodeName,
    '--cartridges', paths.cartridges, '--learning-root', paths.learning,
  ];
}

// What a Linux desktop lacks for the node: an X11 session and the helper programs it drives the desktop with.
export function linuxDesktopProblems(env, hasTool) {
  const problems = [];
  if (env.WAYLAND_DISPLAY || env.XDG_SESSION_TYPE === 'wayland') {
    problems.push('This is a Wayland session; the node refuses Wayland because it cannot guarantee its activity border. '
      + 'Log in to an X11 session ("Ubuntu on Xorg") to run the node.');
  }
  const missing = LinuxDesktopTools.filter(tool => !hasTool(tool));
  if (missing.length > 0) {
    problems.push(`Missing desktop tools: ${missing.join(', ')}. On Debian or Ubuntu: sudo apt install ${missing.join(' ')}`);
  }
  return problems;
}

// The registration an MCP client needs: the binary itself, so no Node.js process sits between client and gateway.
export function mcpRegistration(binary, paths) {
  const quoted = [binary, ...mcpArguments(paths)].map(argument => (/\s/.test(argument) ? `"${argument}"` : argument));
  return {
    claudeCommand: `claude mcp add k-lani-bot -- ${quoted.join(' ')}`,
    json: { mcpServers: { 'k-lani-bot': { command: binary, args: mcpArguments(paths) } } },
  };
}

// setup, node and mcp are the launcher's own commands; help prints usage; everything else belongs to the binary.
export function parseCommand(argv) {
  const [first, ...rest] = argv;
  if (first === 'setup' || first === 'node' || first === 'mcp') {
    return { command: first, rest };
  }
  if (first === undefined || first === 'help' || first === '--help' || first === '-h') {
    return { command: 'help', rest };
  }
  return { command: 'passthrough', rest: argv };
}

export const Usage = `k-lani-bot: your AI learns a desktop program once, then does the whole task in one MCP call.

  k-lani-bot setup [--port <number>] [--backup-requirement off]
      Create a local node with the documented defaults and print how to register the MCP server.
  k-lani-bot node
      Run the local node. Keep it running while your AI works.
  k-lani-bot mcp
      Run the MCP server (the registration printed by setup calls the binary directly instead).
  k-lani-bot <any k-lani-bot-node option>
      Passed to the native binary unchanged, for example --help or --init.`;
