// A WebGPU triangle rendered from a worker thread: main() runs on a worker (the default) and draws into the page's
// canvas through an OffscreenCanvas. Needs a browser with WebGPU.
//
//   plasmabuild build WebAssemblyTriangle -p WebAssembly
//   plasmabuild run WebAssemblyTriangle -p WebAssembly

using PlasmaBuild.Core.Configuration;
using PlasmaBuild.Core.Rules;

public class WebAssemblyTriangleTarget : TargetRules
{
    public WebAssemblyTriangleTarget(BuildContext context) : base(context)
    {
        Type = TargetType.Executable;

        ExtraModules.Add("TriangleModule");

        // The defaults already turn on threads, a worker main(), SIMD and WebGPU.
    }
}
