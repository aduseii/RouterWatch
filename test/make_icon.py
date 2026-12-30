import struct,sys
from PIL import Image
im=Image.open(sys.argv[1]).convert('RGBA'); sizes=[16,20,24,32,48,64,128]; blobs=[]
for n in sizes:
    f=im.resize((n,n),Image.LANCZOS); px=f.load()
    xor=b''.join(bytes((px[x,y][2],px[x,y][1],px[x,y][0],px[x,y][3])) for y in range(n-1,-1,-1) for x in range(n))
    row=((n+31)//32)*4; mask=b''
    for y in range(n-1,-1,-1):
        bits=bytearray(row)
        for x in range(n):
            if px[x,y][3]<128: bits[x//8]|=0x80>>(x%8)
        mask+=bytes(bits)
    blobs.append(struct.pack('<IiiHHIIiiII',40,n,n*2,1,32,0,len(xor)+len(mask),0,0,0,0)+xor+mask)
o=6+16*len(sizes); d=struct.pack('<HHH',0,1,len(sizes)); 
for n,b in zip(sizes,blobs): d+=struct.pack('<BBBBHHII',n,n,0,0,1,32,len(b),o); o+=len(b)
open(sys.argv[2],'wb').write(d+b''.join(blobs))
