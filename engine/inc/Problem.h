#pragma once

#include "Engine.h"
#include <libtorrent/error_code.hpp>
#include <optional>
#include <string>

namespace tt
{
struct StorageOutcome;

struct Problem
{
    ProblemKind kind;
    std::string detail;
    // Why a move did not start. The row and the toast report it instead of
    // the kind, so the window can say why.
    std::optional<ErrorCode> refusal;

    // A failed storage job's problem: `kind` with the failure's detail, or
    // StorageOverloaded when the busy store refused the job, which the
    // failure reports as Overloaded.
    static Problem From(Outcome const& failure, ProblemKind kind);
    static Problem From(StorageOutcome const& failure, ProblemKind kind);
    static Problem From(lt::error_code const& error);
    char const* Code() const;
    bool IsStorage() const;
    bool operator==(Problem const&) const = default;
};

char const* ToString(ProblemKind kind);
}
