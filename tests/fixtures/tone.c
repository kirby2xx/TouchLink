#include <windows.h>
#include <math.h>
short b[44100]; int main(){WAVEFORMATEX f={1,1,44100,88200,2,16,0};HWAVEOUT o;for(int i=0;i<44100;i++)b[i]=3000*sin(i*.06);if(waveOutOpen(&o,WAVE_MAPPER,&f,0,0,0))return 1;WAVEHDR h={(char*)b,sizeof b,0,0,WHDR_BEGINLOOP|WHDR_ENDLOOP,600};waveOutPrepareHeader(o,&h,sizeof h);waveOutWrite(o,&h,sizeof h);Sleep(600000);}
