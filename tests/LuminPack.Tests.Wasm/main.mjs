import { dotnet } from './_framework/dotnet.js'
const runtime = await dotnet.create();
process.exitCode = await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
