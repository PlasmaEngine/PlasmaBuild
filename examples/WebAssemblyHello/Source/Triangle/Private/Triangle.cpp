// A WebGPU triangle drawn from a worker thread. main() runs on a worker (PROXY_TO_PTHREAD) and the page's canvas is
// handed to it as an OffscreenCanvas. WebGPU reports the adapter and device asynchronously, and a canvas shows a
// frame when its thread returns to the browser, so the frame loop is driven by emscripten_set_main_loop rather than
// a blocking while loop.

#include <emscripten/emscripten.h>
#include <emscripten/html5.h>
#include <webgpu/webgpu.h>

#include <cstdio>

namespace
{
    const char* const ShaderSource = R"(
        @vertex
        fn vs_main(@builtin(vertex_index) index : u32) -> @builtin(position) vec4f {
            var positions = array<vec2f, 3>(vec2f(0.0, 0.6), vec2f(-0.6, -0.5), vec2f(0.6, -0.5));
            return vec4f(positions[index], 0.0, 1.0);
        }

        @fragment
        fn fs_main() -> @location(0) vec4f {
            return vec4f(1.0, 0.42, 0.02, 1.0);
        }
    )";

    WGPUInstance g_Instance = nullptr;
    WGPUSurface g_Surface = nullptr;
    WGPUAdapter g_Adapter = nullptr;
    WGPUDevice g_Device = nullptr;
    WGPURenderPipeline g_Pipeline = nullptr;
    WGPUTextureFormat g_Format = WGPUTextureFormat_Undefined;
    int g_Width = 0;
    int g_Height = 0;
    int g_Frames = 0;

    WGPUStringView View(const char* text)
    {
        return WGPUStringView{text, WGPU_STRLEN};
    }

    void CreatePipeline()
    {
        WGPUShaderSourceWGSL wgsl = WGPU_SHADER_SOURCE_WGSL_INIT;
        wgsl.code = View(ShaderSource);
        WGPUShaderModuleDescriptor moduleDescriptor = WGPU_SHADER_MODULE_DESCRIPTOR_INIT;
        moduleDescriptor.nextInChain = &wgsl.chain;
        WGPUShaderModule shader = wgpuDeviceCreateShaderModule(g_Device, &moduleDescriptor);

        WGPUColorTargetState colorTarget = WGPU_COLOR_TARGET_STATE_INIT;
        colorTarget.format = g_Format;

        WGPUFragmentState fragment = WGPU_FRAGMENT_STATE_INIT;
        fragment.module = shader;
        fragment.entryPoint = View("fs_main");
        fragment.targetCount = 1;
        fragment.targets = &colorTarget;

        WGPURenderPipelineDescriptor pipeline = WGPU_RENDER_PIPELINE_DESCRIPTOR_INIT;
        pipeline.vertex.module = shader;
        pipeline.vertex.entryPoint = View("vs_main");
        pipeline.fragment = &fragment;
        g_Pipeline = wgpuDeviceCreateRenderPipeline(g_Device, &pipeline);
        wgpuShaderModuleRelease(shader);
    }

    void ConfigureSurface()
    {
        emscripten_get_canvas_element_size("#canvas", &g_Width, &g_Height);

        WGPUSurfaceCapabilities capabilities = WGPU_SURFACE_CAPABILITIES_INIT;
        wgpuSurfaceGetCapabilities(g_Surface, g_Adapter, &capabilities);
        g_Format = capabilities.formatCount > 0 ? capabilities.formats[0] : WGPUTextureFormat_BGRA8Unorm;
        wgpuSurfaceCapabilitiesFreeMembers(capabilities);

        WGPUSurfaceConfiguration configuration = WGPU_SURFACE_CONFIGURATION_INIT;
        configuration.device = g_Device;
        configuration.format = g_Format;
        configuration.width = static_cast<uint32_t>(g_Width);
        configuration.height = static_cast<uint32_t>(g_Height);
        wgpuSurfaceConfigure(g_Surface, &configuration);
    }

    void Frame()
    {
        if (g_Pipeline == nullptr)
        {
            return; // Still waiting for the device.
        }

        WGPUSurfaceTexture surfaceTexture = WGPU_SURFACE_TEXTURE_INIT;
        wgpuSurfaceGetCurrentTexture(g_Surface, &surfaceTexture);
        if (surfaceTexture.status != WGPUSurfaceGetCurrentTextureStatus_SuccessOptimal &&
            surfaceTexture.status != WGPUSurfaceGetCurrentTextureStatus_SuccessSuboptimal)
        {
            return;
        }

        WGPUTextureView view = wgpuTextureCreateView(surfaceTexture.texture, nullptr);
        WGPUCommandEncoder encoder = wgpuDeviceCreateCommandEncoder(g_Device, nullptr);

        WGPURenderPassColorAttachment color = WGPU_RENDER_PASS_COLOR_ATTACHMENT_INIT;
        color.view = view;
        color.loadOp = WGPULoadOp_Clear;
        color.storeOp = WGPUStoreOp_Store;
        color.clearValue = WGPUColor{0.06, 0.07, 0.08, 1.0};

        WGPURenderPassDescriptor passDescriptor = WGPU_RENDER_PASS_DESCRIPTOR_INIT;
        passDescriptor.colorAttachmentCount = 1;
        passDescriptor.colorAttachments = &color;

        WGPURenderPassEncoder pass = wgpuCommandEncoderBeginRenderPass(encoder, &passDescriptor);
        wgpuRenderPassEncoderSetPipeline(pass, g_Pipeline);
        wgpuRenderPassEncoderDraw(pass, 3, 1, 0, 0);
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);

        WGPUCommandBuffer commands = wgpuCommandEncoderFinish(encoder, nullptr);
        wgpuQueueSubmit(wgpuDeviceGetQueue(g_Device), 1, &commands);
        wgpuCommandBufferRelease(commands);
        wgpuCommandEncoderRelease(encoder);
        wgpuTextureViewRelease(view);
        wgpuTextureRelease(surfaceTexture.texture);

        if (++g_Frames == 60)
        {
            std::printf("Rendered 60 frames at %dx%d\n", g_Width, g_Height);
        }
    }

    void OnDevice(WGPURequestDeviceStatus status, WGPUDevice device, WGPUStringView message, void*, void*)
    {
        if (status != WGPURequestDeviceStatus_Success)
        {
            std::printf("No WebGPU device: %.*s\n", static_cast<int>(message.length), message.data);
            return;
        }

        g_Device = device;
        ConfigureSurface();
        CreatePipeline();
        std::printf("WebGPU device ready\n");
    }

    void OnAdapter(WGPURequestAdapterStatus status, WGPUAdapter adapter, WGPUStringView message, void*, void*)
    {
        if (status != WGPURequestAdapterStatus_Success)
        {
            std::printf("No WebGPU adapter: %.*s\n", static_cast<int>(message.length), message.data);
            return;
        }

        g_Adapter = adapter;
        WGPURequestDeviceCallbackInfo callback = WGPU_REQUEST_DEVICE_CALLBACK_INFO_INIT;
        callback.mode = WGPUCallbackMode_AllowSpontaneous;
        callback.callback = OnDevice;
        wgpuAdapterRequestDevice(g_Adapter, nullptr, callback);
    }
}

int main()
{
    g_Instance = wgpuCreateInstance(nullptr);

    WGPUEmscriptenSurfaceSourceCanvasHTMLSelector canvas = WGPU_EMSCRIPTEN_SURFACE_SOURCE_CANVAS_HTML_SELECTOR_INIT;
    canvas.selector = View("#canvas");
    WGPUSurfaceDescriptor surfaceDescriptor = WGPU_SURFACE_DESCRIPTOR_INIT;
    surfaceDescriptor.nextInChain = &canvas.chain;
    g_Surface = wgpuInstanceCreateSurface(g_Instance, &surfaceDescriptor);

    WGPURequestAdapterOptions options = WGPU_REQUEST_ADAPTER_OPTIONS_INIT;
    options.compatibleSurface = g_Surface;
    options.powerPreference = WGPUPowerPreference_HighPerformance;
    WGPURequestAdapterCallbackInfo callback = WGPU_REQUEST_ADAPTER_CALLBACK_INFO_INIT;
    callback.mode = WGPUCallbackMode_AllowSpontaneous;
    callback.callback = OnAdapter;
    wgpuInstanceRequestAdapter(g_Instance, &options, callback);

    // Returns to the browser between frames; never returns here.
    emscripten_set_main_loop(Frame, 0, true);
    return 0;
}
