/* Forced into every file of the plugin on MSVC: the VLC 3 headers expect the types and names of a POSIX compiler. */
#ifndef AMPLET_MSVC_COMPAT_H
#define AMPLET_MSVC_COMPAT_H
#ifdef _MSC_VER
/* windows.h without its old winsock: vlc_interrupt.h brings winsock2.h, and the two do not go together */
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <BaseTsd.h>
#include <string.h>
typedef SSIZE_T ssize_t;
#ifndef strcasecmp
#define strcasecmp _stricmp
#define strncasecmp _strnicmp
#endif
#endif
#endif
