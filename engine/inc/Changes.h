#pragma once

#include "Engine.h"
#include "Log.h"
#include "Store.h"
#include <deque>
#include <filesystem>
#include <functional>

namespace tt
{
// Edits to the saved document run one at a time, in order. A change that
// commits holds the queue until its write completes, so the next change
// edits a document that includes it.
class Changes
{
public:
    // A give-back can hold two full paths per file of a large torrent.
    static constexpr std::size_t fileLimit = 256 << 20;

    Changes(Store& store, std::filesystem::path file, Log& log);
    // Returns false, and queues nothing, when the queue is full. A change that
    // waits for no other runs at once, and the caller gets its exception, so a
    // command can still answer with it.
    bool Queue(std::function<void()> change);
    // Commits `document`, which the storage worker encodes, so the engine
    // thread never serializes it. A change calls this at most once.
    template <typename Document>
    void Commit(Document document, std::function<void(Outcome)> completion)
    {
        Write([document = std::move(document)] { return document.ToJson(); }, std::move(completion));
    }
    bool IsIdle() const;

private:
    void Write(std::function<Json()> encode, std::function<void(Outcome)> completion);
    void Next();
    // Runs a change that waited, or the completion of a commit, and logs its
    // exception, so the changes after it still run.
    void Isolate(std::function<void()> const& step);
    Store& store_;
    std::filesystem::path file_;
    Log& log_;
    std::deque<std::function<void()>> queue_;
    bool committing_ = false;
};
}
