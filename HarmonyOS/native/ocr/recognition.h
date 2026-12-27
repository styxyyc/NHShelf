#pragma once
#include <cstddef>
#include <cstdint>
#include <string>
#include <vector>

namespace ink {
struct Bytes { const unsigned char *p; size_t count; };
struct Models { Bytes detector, detWeights, reader, recWeights, korean, koWeights; };
struct Line {
    int x, y, width, height;
    float score;
    std::string text;
};
uint64_t ticket() noexcept;
void cancel() noexcept;
std::vector<Line> recognize(uint64_t id, Bytes rgba, int width, int height, const Models & models);
}
