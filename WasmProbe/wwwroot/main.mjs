import { dotnet } from './_framework/dotnet.js';

// Runs Program.Main on the Mono WebAssembly runtime and exits with its return code.
const exitCode = await dotnet.runMainAndExit();
process.exit(exitCode);
