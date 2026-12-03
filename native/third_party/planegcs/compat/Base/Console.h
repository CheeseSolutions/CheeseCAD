// Compat stub replacing FreeCAD's Base/Console.h. PlaneGCS only uses it for debug
// logging; CheeseCAD discards those messages.
#pragma once
#include <utility>

namespace Base
{
class ConsoleStub
{
public:
    template<typename... Args>
    void log(Args&&...) const
    {}
    template<typename... Args>
    void warning(Args&&...) const
    {}
    template<typename... Args>
    void error(Args&&...) const
    {}
    template<typename... Args>
    void message(Args&&...) const
    {}
};

inline ConsoleStub Console()
{
    return {};
}
}  // namespace Base
