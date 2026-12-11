// A console program for the WebAssembly platform: threads on Web Workers, SIMD, and a plugin module that registers
// itself from a static initializer (monolithic builds keep it).
//
//   plasmabuild build WebAssemblyHello -p WebAssembly
//   plasmabuild run WebAssemblyHello -p WebAssembly --device node -- first second

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class WebAssemblyHelloTarget : TargetRules
{
    public WebAssemblyHelloTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;

        ExtraModules.Add("HelloAppModule");
        ExtraModules.Add("HelloPluginModule");

        // A console program draws nothing.
        WebAssemblySettings.WebGpu = false;
    }
}
