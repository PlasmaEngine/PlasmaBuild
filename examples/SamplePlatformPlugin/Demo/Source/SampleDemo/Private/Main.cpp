// Demo program for the sample platform plugin.

#include <cstdio>
#include <fstream>
#include <string>

int main(int argc, char** argv)
{
#if SAMPLE_DEVICE
    std::printf("Hello from the sample device.\n");
#else
    std::printf("Hello from the host.\n");
#endif

    // The package puts the target's data folders under data/.
    std::ifstream data("data/hello.txt");
    std::string line;
    if (std::getline(data, line))
    {
        std::printf("data/hello.txt: %s\n", line.c_str());
    }

    for (int i = 1; i < argc; ++i)
    {
        std::printf("Argument %d: %s\n", i, argv[i]);
    }

    return 0;
}
