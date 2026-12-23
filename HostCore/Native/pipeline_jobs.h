// A pipeline to build, as bytes: everything the driver is told about it, copied out of the app's own structs, so
// another process can build it (pipeline_worker.c). pipeline_farm.h writes them, the worker reads them.
//
// A job is: path of its cache file, then the VkPipelineLayout as set layouts and push constants, then the pipeline.
// Structs are copied as they are (the two programs are built together, from the same headers); a pointer in one is
// followed and what it points at written after it. An app struct with a pNext chain is not written: such a pipeline is
// built where it was asked for.

#ifndef XANADU_PIPELINE_JOBS
#define XANADU_PIPELINE_JOBS

#include <stdint.h>
#include <stdlib.h>
#include <string.h>

enum { JOB_COMPUTE = 1, JOB_GRAPHICS = 2 };

/// Bytes being written (size grows) or read (read moves on, bad once something didn't fit).
typedef struct
{
    uint8_t *data;
    size_t size, room, read;
    int bad;
} Bytes;

static void write_bytes(Bytes *b, const void *data, size_t size)
{
    if (b->size + size + 8 > b->room)
    {
        b->room = (b->size + size + 8) * 2;
        b->data = realloc(b->data, b->room);
    }
    if (size)
        memcpy(b->data + b->size, data, size);
    // Every item starts on 8 bytes, so the reader can point at structs in place.
    size_t padded = (size + 7) & ~(size_t)7;
    memset(b->data + b->size + size, 0, padded - size);
    b->size += padded;
}

static void write_count(Bytes *b, uint64_t count) { write_bytes(b, &count, sizeof count); }

/// `count` items of `each` bytes, the count first.
static void write_items(Bytes *b, const void *items, uint64_t count, size_t each)
{
    write_count(b, items ? count : 0);
    if (items && count)
        write_bytes(b, items, count * each);
}

static void write_text(Bytes *b, const char *text) { write_items(b, text, strlen(text) + 1, 1); }

/// The next `size` bytes, in place; NULL (and bad) past the end.
static inline void *read_bytes(Bytes *b, size_t size)
{
    size_t padded = (size + 7) & ~(size_t)7;
    if (b->bad || padded > b->size - b->read)
    {
        b->bad = 1;
        return NULL;
    }
    void *at = b->data + b->read;
    b->read += padded;
    return at;
}

static inline uint64_t read_count(Bytes *b)
{
    uint64_t *count = read_bytes(b, sizeof *count);
    return count ? *count : 0;
}

static inline void *read_items(Bytes *b, uint32_t *count, size_t each)
{
    *count = (uint32_t)read_count(b);
    return *count ? read_bytes(b, *count * each) : NULL;
}

#endif
