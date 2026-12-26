#ifndef PRINTFSTDOUTEXTENSION_H
#define PRINTFSTDOUTEXTENSION_H

#ifdef __cplusplus
extern "C" {
#endif

typedef void (*stdOutHandler)(const char*, void*);

extern int redirected_printf(const char* format, ...);
extern void __android_log_print(int severity, const char* tag, const char* msg, ...);
extern void setPrintfStdOutHandler(stdOutHandler funcPtr, void* userData);
extern int isPrintfStdOutHandlerSet(void);

#ifdef __cplusplus
}
#endif

#endif // PRINTFSTDOUTEXTENSION_H
