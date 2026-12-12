// LD_PRELOAD logger for /dev/hidraw* traffic (used to record the Windows software under Wine).
// Build:  gcc -shared -fPIC -O2 -o hidlog.so hidlog.c -ldl
// Use:    HIDLOG=/path/log.txt LD_PRELOAD=/path/hidlog.so wine ...
#define _GNU_SOURCE
#include <dlfcn.h>
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <time.h>
#include <unistd.h>

#define MAXFD 4096
static char is_hid[MAXFD];
static pthread_mutex_t mu = PTHREAD_MUTEX_INITIALIZER;

static void logline(const char *tag, int fd, const void *buf, long n) {
    const char *path = getenv("HIDLOG");
    if (!path) return;
    struct timespec ts;
    clock_gettime(CLOCK_REALTIME, &ts);
    pthread_mutex_lock(&mu);
    FILE *f = fopen(path, "a");
    if (f) {
        fprintf(f, "%ld.%06ld %d %s fd=%d n=%ld", (long)ts.tv_sec, ts.tv_nsec / 1000, getpid(), tag, fd, n);
        const unsigned char *p = buf;
        for (long i = 0; p && i < n && i < 128; i++) fprintf(f, " %02x", p[i]);
        fputc('\n', f);
        fclose(f);
    }
    pthread_mutex_unlock(&mu);
}

static void track(int fd, const char *path) {
    if (fd >= 0 && fd < MAXFD && path && strncmp(path, "/dev/hidraw", 11) == 0) {
        is_hid[fd] = 1;
        logline(path, fd, NULL, 0);
    }
}

#define REAL(name) static __typeof__(name) *real_##name; if (!real_##name) real_##name = dlsym(RTLD_NEXT, #name)

int open(const char *path, int flags, ...) {
    REAL(open);
    mode_t m = 0;
    if (flags & O_CREAT) { va_list a; va_start(a, flags); m = va_arg(a, int); va_end(a); }
    int fd = real_open(path, flags, m);
    track(fd, path);
    return fd;
}
int open64(const char *path, int flags, ...) {
    REAL(open64);
    mode_t m = 0;
    if (flags & O_CREAT) { va_list a; va_start(a, flags); m = va_arg(a, int); va_end(a); }
    int fd = real_open64(path, flags, m);
    track(fd, path);
    return fd;
}
int openat(int dirfd, const char *path, int flags, ...) {
    REAL(openat);
    mode_t m = 0;
    if (flags & O_CREAT) { va_list a; va_start(a, flags); m = va_arg(a, int); va_end(a); }
    int fd = real_openat(dirfd, path, flags, m);
    track(fd, path);
    return fd;
}
int close(int fd) {
    REAL(close);
    if (fd >= 0 && fd < MAXFD && is_hid[fd]) { is_hid[fd] = 0; logline("CLOSE", fd, NULL, 0); }
    return real_close(fd);
}
ssize_t write(int fd, const void *buf, size_t n) {
    REAL(write);
    ssize_t r = real_write(fd, buf, n);
    if (fd >= 0 && fd < MAXFD && is_hid[fd]) logline("W", fd, buf, (long)n);
    return r;
}
ssize_t read(int fd, void *buf, size_t n) {
    REAL(read);
    ssize_t r = real_read(fd, buf, n);
    if (r > 0 && fd >= 0 && fd < MAXFD && is_hid[fd]) logline("R", fd, buf, (long)r);
    return r;
}
int ioctl(int fd, unsigned long req, ...) {
    REAL(ioctl);
    va_list a; va_start(a, req); void *arg = va_arg(a, void *); va_end(a);
    int r = real_ioctl(fd, req, arg);
    if (fd >= 0 && fd < MAXFD && is_hid[fd]) {
        char tag[32];
        snprintf(tag, sizeof tag, "IOCTL:%08lx", req);
        long len = (long)((req >> 16) & 0x3fff);
        logline(tag, fd, arg, len > 64 ? 64 : len);
    }
    return r;
}
