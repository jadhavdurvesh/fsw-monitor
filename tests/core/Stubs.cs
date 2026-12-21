namespace Windows.UI { public struct Color { public byte A,R,G,B; public static Color FromArgb(byte a,byte r,byte g,byte b)=>new(){A=a,R=r,G=g,B=b}; } }
