// Mock of AMD's driver library, compiled against AMD's own headers, to prove TouchLink's struct layouts match.
#include <windows.h>
#include "adl_sdk.h"
#include "adl_structures.h"
#include "adl_defines.h"
#define X __declspec(dllexport)
static int log_block[2+2+2*ADL_PMLOG_MAX_SENSORS];
X int ADL2_Main_Control_Create(ADL_MAIN_MALLOC_CALLBACK cb,int n,ADL_CONTEXT_HANDLE*c){void*p=cb(16);*c=p;return p?0:-1;}
X int ADL2_Main_Control_Destroy(ADL_CONTEXT_HANDLE c){return 0;}
X int ADL2_Adapter_NumberOfAdapters_Get(ADL_CONTEXT_HANDLE c,int*n){*n=2;return 0;}
X int ADL2_Adapter_AdapterInfo_Get(ADL_CONTEXT_HANDLE c,LPAdapterInfo a,int sz){if(sz!=2*sizeof(AdapterInfo))return -3;
 a[0].iAdapterIndex=0;a[0].iPresent=1;strcpy(a[0].strAdapterName,"AMD Radeon(TM) Graphics");
 a[1].iAdapterIndex=7;a[1].iPresent=1;strcpy(a[1].strAdapterName,"AMD Radeon RX 9070 XT");return 0;}
X int ADL2_New_QueryPMLogData_Get(ADL_CONTEXT_HANDLE c,int i,ADLPMLogDataOutput*o){if(i!=7||o->size!=sizeof(*o))return -3;
#define S(k,v) o->sensors[k].supported=1;o->sensors[k].value=v
 S(PMLOG_INFO_ACTIVITY_GFX,73);S(PMLOG_CLK_GFXCLK,2970);S(PMLOG_TEMPERATURE_EDGE,58);S(PMLOG_BOARD_POWER,304);return 0;}
X int ADL2_Device_PMLog_Device_Create(ADL_CONTEXT_HANDLE c,int i,ADL_D3DKMT_HANDLE*d){*d=5;return 0;}
X int ADL2_Device_PMLog_Device_Destroy(ADL_CONTEXT_HANDLE c,ADL_D3DKMT_HANDLE d){return 0;}
X int ADL2_Adapter_PMLog_Support_Get(ADL_CONTEXT_HANDLE c,int i,ADLPMLogSupportInfo*s){memset(s,0,sizeof*s);s->usSensors[0]=ADL_PMLOG_TEMPERATURE_HOTSPOT;s->usSensors[1]=ADL_PMLOG_TEMPERATURE_MEM;s->usSensors[2]=ADL_PMLOG_FAN_RPM;return 0;}
X int ADL2_Adapter_PMLog_Start(ADL_CONTEXT_HANDLE c,int i,ADLPMLogStartInput*in,ADLPMLogStartOutput*o,ADL_D3DKMT_HANDLE d){
 if(d!=5||in->ulSampleRate!=1000||in->usSensors[2]!=ADL_PMLOG_FAN_RPM||in->usSensors[3]!=0)return -3;
 ADLPMLogData*l=(void*)log_block;l->ulVersion=1;l->ulValues[0][0]=27;l->ulValues[0][1]=81;l->ulValues[1][0]=9;l->ulValues[1][1]=84;l->ulValues[2][0]=14;l->ulValues[2][1]=1450;o->pLoggingAddress=l;return 0;}
X int ADL2_Adapter_PMLog_Stop(ADL_CONTEXT_HANDLE c,int i,ADL_D3DKMT_HANDLE d){return 0;}
