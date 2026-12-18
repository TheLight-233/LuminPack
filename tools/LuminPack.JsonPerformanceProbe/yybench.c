/* Build as a separate C executable with the unmodified yyjson.c and yyjson.h.
 * The parent supplies one document and times nothing on behalf of this worker. */
#ifndef _WIN32
#define _POSIX_C_SOURCE 200809L
#endif
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include "yyjson.h"

#if YYJSON_VERSION_HEX != 0x000D00
#error Build this probe against yyjson 0.13.0
#endif

#ifdef _WIN32
#include <windows.h>
static int64_t ticks(void) {
    LARGE_INTEGER value;
    QueryPerformanceCounter(&value);
    return value.QuadPart;
}
static double nanoseconds_per_tick(void) {
    LARGE_INTEGER frequency;
    QueryPerformanceFrequency(&frequency);
    return 1e9 / (double)frequency.QuadPart;
}
#else
#include <time.h>
static int64_t ticks(void) {
    struct timespec value;
    if (clock_gettime(CLOCK_MONOTONIC, &value) != 0) abort();
    return (int64_t)value.tv_sec * 1000000000 + value.tv_nsec;
}
static double nanoseconds_per_tick(void) { return 1.0; }
#endif

#include "character_save.h"

/* Count requests on one untimed read only. Realloc counts the requested
 * size in full. This measures allocation traffic, not peak memory. */
static void *allocate(void *context, size_t size) {
    *(size_t *)context += size;
    return malloc(size);
}
static void *resize(void *context, void *ptr, size_t old_size, size_t size) {
    (void)old_size;
    *(size_t *)context += size;
    return realloc(ptr, size);
}
static void release(void *context, void *ptr) {
    (void)context;
    free(ptr);
}

static uint64_t read_batch(char *input, size_t size, yyjson_alc *allocator, int count) {
    uint64_t consumed = 0;
    for (int i = 0; i < count; ++i) {
        yyjson_doc *doc = yyjson_read_opts(input, size, 0, allocator, NULL);
        if (!doc) return 0;
        consumed += yyjson_doc_get_read_size(doc);
        yyjson_doc_free(doc);
    }
    return consumed;
}

static uint64_t write_batch(const yyjson_doc *doc, char *output, size_t capacity, int count) {
    uint64_t written = 0;
    for (int i = 0; i < count; ++i)
        written += yyjson_write_buf(output, capacity, doc, 0, NULL);
    return written;
}

int main(int argc, char **argv) {
    if ((argc != 3 && argc != 4) || yyjson_version() != YYJSON_VERSION_HEX) return 1;
    FILE *file = fopen(argv[1], "rb");
    if (!file || fseek(file, 0, SEEK_END) != 0) return 2;
    long length = ftell(file);
    if (length <= 0 || (size_t)length > (SIZE_MAX - 4096) / 8) return 3;
    rewind(file);
    size_t size = (size_t)length;
    char *input = (char *)malloc(size);
    if (!input || fread(input, 1, size, file) != size) return 4;
    fclose(file);

    size_t requested = 0;
    yyjson_alc counter = {allocate, resize, release, &requested};
    if (read_batch(input, size, &counter, 1) != size) return 5;
    yyjson_doc *doc = yyjson_read(input, size, 0);
    if (!doc || yyjson_doc_get_read_size(doc) != size) return 6;
    size_t capacity = size * 8 + 4096;
    char *output = (char *)malloc(capacity);
    if (!output) return 7;
    size_t written = yyjson_write_buf(output, capacity, doc, 0, NULL);
    if (!written) return 8;
    file = fopen(argv[2], "wb");
    if (!file || fwrite(output, 1, written, file) != written || fclose(file)) return 9;

    size_t reserved = yyjson_read_max_memory_usage(size, 0);
    void *memory = malloc(reserved);
    yyjson_alc pool;
    if (!memory || !yyjson_alc_pool_init(&pool, memory, reserved)) return 10;
    if (read_batch(input, size, &pool, 1) != size) return 11;
    save_context save = {0};
    size_t typed_size = 0;
    if (argc == 4) {
        save.arena.capacity = size * 4 + 4096;
        save.arena.memory = malloc(save.arena.capacity);
        save.values = yyjson_doc_get_val_count(doc) + 8;
        if (!save.arena.memory || save_read_batch(&save, input, size, &pool, 1) != size) return 14;
        /* The source DOM has been freed. The mutable writer uses the same pool. */
        typed_size = (size_t)save_write_batch(&save, output, capacity, &pool, 1);
        if (!typed_size) return 15;
        file = fopen(argv[3], "wb");
        if (!file || fwrite(output, 1, typed_size, file) != typed_size || fclose(file)) return 16;
    }
    double scale = nanoseconds_per_tick();
    printf("%s %zu %zu %zu", YYJSON_VERSION_STRING, requested, written, reserved);
    if (typed_size) printf(" %zu %zu %zu", typed_size, save.arena.used, save.arena.capacity);
    putchar('\n');
    fflush(stdout);

    /* Commands and replies are outside every timed batch. */
    char op;
    int count;
    while (scanf(" %c%d", &op, &count) == 2 && count > 0) {
        uint64_t total;
        int64_t start, end;
        size_t expected = size;
        if (typed_size && op == 'T') {
            start = ticks();
            total = save_read_batch(&save, input, size, &pool, count);
            end = ticks();
        } else if (typed_size && op == 'B') {
            expected = typed_size;
            start = ticks();
            total = save_write_batch(&save, output, capacity, &pool, count);
            end = ticks();
        } else if (op == 'W') {
            expected = written;
            start = ticks();
            total = write_batch(doc, output, capacity, count);
            end = ticks();
        } else if (op == 'P' || op == 'R') {
            yyjson_alc *allocator = op == 'P' ? &pool : NULL;
            start = ticks();
            total = read_batch(input, size, allocator, count);
            end = ticks();
        } else return 12;
        if (total != (uint64_t)expected * count) return 13;
        printf("%.6f\n", (double)(end - start) * scale / count);
        fflush(stdout);
    }

    yyjson_doc_free(doc);
    free(save.arena.memory);
    free(memory);
    free(output);
    free(input);
    return 0;
}
