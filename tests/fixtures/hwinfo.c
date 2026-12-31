#include <windows.h>
#include <time.h>
#pragma pack(push,1)
typedef struct{DWORD sig,ver,rev;__int64 poll;DWORD oS,sS,nS,oR,sR,nR;}H; typedef struct{DWORD type,idx,id;char lo[128],lu[128],unit[16];double v,mn,mx,av;}R;
#pragma pack(pop)
int main(){HANDLE m=CreateFileMappingW((HANDLE)-1,0,PAGE_READWRITE,0,65536,L"Global\\HWiNFO_SENS_SM2");char*p=MapViewOfFile(m,FILE_MAP_WRITE,0,0,0);H*h=(H*)p;h->sig=0x53695748;h->poll=time(0);h->oR=1024;h->sR=sizeof(R);h->nR=2;R*r=(R*)(p+1024);r[0].type=2;strcpy(r[0].lo,"CPU (Tctl/Tdie)");r[0].v=1;r[1].type=1;strcpy(r[1].lo,"CPU (Tctl/Tdie)");r[1].v=67.25;Sleep(600000);}
