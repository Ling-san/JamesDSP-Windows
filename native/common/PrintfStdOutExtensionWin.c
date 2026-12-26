#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>

typedef void (*stdOutHandler)(const char*, void*);

static stdOutHandler g_printfHandler = NULL;
static void* g_printfUserData = NULL;

int redirected_printf(const char* format, ...)
{
    if (!format) return 0;
    va_list ap;
    va_start(ap, format);
    va_list apCopy;
    va_copy(apCopy, ap);
    int needed = vsnprintf(NULL, 0, format, ap);
    va_end(ap);
    if (needed < 0)
    {
        va_end(apCopy);
        return needed;
    }
    char stackBuf[512];
    char* outBuf = stackBuf;
    if ((size_t)needed + 1 > sizeof(stackBuf))
    {
        outBuf = (char*)malloc((size_t)needed + 1);
        if (!outBuf)
        {
            va_end(apCopy);
            return -1;
        }
    }
    int written = vsnprintf(outBuf, (size_t)needed + 1, format, apCopy);
    va_end(apCopy);
    if (written >= 0 && g_printfHandler != NULL)
    {
        g_printfHandler(outBuf, g_printfUserData);
    }
    if (outBuf != stackBuf) free(outBuf);
    return written;
}

void __android_log_print(int severity, const char* tag, const char* fmt, ...)
{
    (void)severity;
    if (!tag) tag = "JamesDSP";
    if (!fmt) return;
    char body[1024];
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(body, sizeof(body), fmt, ap);
    va_end(ap);
    char full[1152];
    snprintf(full, sizeof(full), "%s: %s", tag, body);
    if (g_printfHandler != NULL)
    {
        g_printfHandler(full, g_printfUserData);
    }
}

void setPrintfStdOutHandler(stdOutHandler funcPtr, void* userData)
{
    g_printfHandler = funcPtr;
    g_printfUserData = userData;
}

int isPrintfStdOutHandlerSet(void)
{
    return g_printfHandler != NULL ? 1 : 0;
}
