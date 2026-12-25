// Device heat for Kinetik (Shell/Thermal.cs): 0 nominal, 1 fair, 2 serious, 3 critical.
#import <Foundation/Foundation.h>

extern "C" int KinetikThermalState(void)
{
    return (int)[[NSProcessInfo processInfo] thermalState];
}
