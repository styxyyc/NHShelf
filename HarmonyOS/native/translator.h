#pragma once
#include <cstdint>
#include <string>

namespace shelf {
// Take the ticket before dispatching to the worker. cancel() is safe on the UI thread.
uint64_t ticket() noexcept;
uint64_t cancel() noexcept;
std::string translate(uint64_t request, const std::string & path, const std::string & language,
                      const std::string & text);
void release(uint64_t request);
}
