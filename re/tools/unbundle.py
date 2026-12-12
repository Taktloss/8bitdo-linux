import sys, struct, os, zlib
SIG = bytes.fromhex("8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae")
data = open(sys.argv[1],'rb').read(); out = sys.argv[2]
i = data.find(SIG); hdr = struct.unpack_from('<q', data, i-8)[0]
p = hdr
def rstr(p):
    n=0; s=0
    while True:
        b=data[p]; p+=1; n|=(b&0x7f)<<s; s+=7
        if not b&0x80: break
    return data[p:p+n].decode(), p+n
major, minor, cnt = struct.unpack_from('<IIi', data, p); p+=12
bid, p = rstr(p)
if major>=2: p += 8*4 + 8
print("bundle v",major,minor,"files",cnt)
for _ in range(cnt):
    off,size = struct.unpack_from('<qq',data,p); p+=16
    csize=0
    if major>=6: csize=struct.unpack_from('<q',data,p)[0]; p+=8
    typ=data[p]; p+=1
    path,p=rstr(p)
    blob=data[off:off+(csize or size)]
    if csize: blob=zlib.decompress(blob,-15)
    fp=os.path.join(out,path.replace('\\','/')); os.makedirs(os.path.dirname(fp) or out,exist_ok=True)
    open(fp,'wb').write(blob); print(typ,size,path)
