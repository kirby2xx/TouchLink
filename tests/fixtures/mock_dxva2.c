#include <windows.h>
typedef struct{HANDLE h;WCHAR d[128];}__attribute__((packed)) PM; static DWORD br=40,co=70,in=15;
#define X __declspec(dllexport) BOOL WINAPI
X GetNumberOfPhysicalMonitorsFromHMONITOR(HMONITOR m,LPDWORD n){*n=1;return 1;}
X GetPhysicalMonitorsFromHMONITOR(HMONITOR m,DWORD n,PM*a){a[0].h=(HANDLE)77;return 1;}
X DestroyPhysicalMonitor(HANDLE h){return h==(HANDLE)77;}
X GetVCPFeatureAndVCPFeatureReply(HANDLE h,BYTE c,DWORD*t,LPDWORD cur,LPDWORD max){if(h!=(HANDLE)77)return 0;*cur=c==0x10?br:c==0x12?co:in;*max=c==0x60?27:80;return 1;}
X SetVCPFeature(HANDLE h,BYTE c,DWORD v){if(h!=(HANDLE)77)return 0;if(c==0x10)br=v;else if(c==0x12)co=v;else in=v;return 1;}
