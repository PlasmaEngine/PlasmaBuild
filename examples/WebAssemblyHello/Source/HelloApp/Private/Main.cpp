#include "HelloCore.h"

#include <atomic>
#include <cstdio>
#include <thread>
#include <vector>

#if defined(__wasm_simd128__)
#include <wasm_simd128.h>
#endif

int main(int argc, char** argv)
{
    std::printf("Hello from WebAssembly\n");
    for (int i = 1; i < argc; ++i)
    {
        std::printf("argument %d: %s\n", i, argv[i]);
    }

    std::atomic<int> total{0};
    std::vector<std::thread> workers;
    for (int i = 1; i <= 4; ++i)
    {
        workers.emplace_back([&total, i] { total += i; });
    }
    for (std::thread& worker : workers)
    {
        worker.join();
    }
    std::printf("threads: %d\n", total.load());

#if defined(__wasm_simd128__)
    v128_t sum = wasm_i32x4_add(wasm_i32x4_make(1, 2, 3, 4), wasm_i32x4_splat(10));
    std::printf("simd: %d\n", wasm_i32x4_extract_lane(sum, 3));
#else
    std::printf("simd: off\n");
#endif

    for (const std::string& plugin : RegisteredPlugins())
    {
        std::printf("plugin: %s\n", plugin.c_str());
    }

    return RegisteredPlugins().empty() ? 1 : 0;
}
