// A window that records everything it receives into a file.
#include <windows.h>
#include <stdio.h>
static FILE*f; LRESULT CALLBACK P(HWND h,UINT m,WPARAM w,LPARAM l){switch(m){case WM_PAINT:{PAINTSTRUCT q;HDC d=BeginPaint(h,&q);for(int y=0;y<6;y++)for(int x=0;x<10;x++){RECT r={x*128,y*120,x*128+128,y*120+120};HBRUSH b=CreateSolidBrush(RGB(x*25,y*45,180-x*9));FillRect(d,&r,b);DeleteObject(b);WCHAR t[8];wsprintfW(t,L"%c%d",'A'+x,y+1);SetBkMode(d,TRANSPARENT);SetTextColor(d,0xffffff);TextOutW(d,x*128+50,y*120+50,t,2);}EndPaint(h,&q);return 0;}case WM_APP:InvalidateRect(h,0,1);return 0;
case WM_KEYDOWN:case WM_SYSKEYDOWN:fprintf(f,"DOWN %X\n",(int)w);break;case WM_KEYUP:fprintf(f,"UP %X\n",(int)w);break;case WM_CHAR:fprintf(f,"CHAR %X\n",(int)w);break;
case WM_LBUTTONDOWN:fprintf(f,"LDOWN\n");break;case WM_LBUTTONUP:fprintf(f,"LUP\n");break;case WM_RBUTTONDOWN:fprintf(f,"RDOWN\n");break;case WM_MOUSEWHEEL:fprintf(f,"WHEEL %d\n",(short)HIWORD(w));break;case WM_MOUSEMOVE:fprintf(f,"MOVE %d %d\n",(short)LOWORD(l),(short)HIWORD(l));break;}
fflush(f);return DefWindowProcW(h,m,w,l);}
int WINAPI wWinMain(HINSTANCE i,HINSTANCE p,LPWSTR c,int s){f=_wfopen(c,L"w");WNDCLASSW k={0};k.lpfnWndProc=P;k.hInstance=i;k.lpszClassName=L"T";k.hbrBackground=(HBRUSH)5;RegisterClassW(&k);HWND h=CreateWindowW(L"T",L"Target",WS_POPUP|WS_VISIBLE,0,0,1280,720,0,0,i,0);SetForegroundWindow(h);SetFocus(h);SetCursorPos(400,300);fprintf(f,"READY\n");fflush(f);MSG m;while(GetMessageW(&m,0,0,0)>0){TranslateMessage(&m);DispatchMessageW(&m);}return 0;}
