# Makes size.slang for Lab/layout_scaling: mirrors its prep (the tree) to count the levels and the jumping rounds.
# python3 make_size.py <nodes> <deepest> size.slang
import sys
M = 0xFFFFFFFF
def h32(x):
    x &= M; x ^= x >> 16; x = (x * 0x7feb352d) & M; x ^= x >> 15; x = (x * 0x846ca68b) & M; x ^= x >> 16; return x
N, CAP, out = int(sys.argv[1]), int(sys.argv[2]), sys.argv[3]
SEED = 0x1234567
NO = M
par = [NO]*N; dep = [0]*N; bits=[0]*N; fixed=[(0,0)]*N; pg=[(0,0)]*N
lastAt = [0]*64; deepest = 0
for v in range(N):
    h = h32(((v * 0x9E3779B9) & M) ^ SEED)
    if v > 0:
        if (h & 3) == 0 and dep[v-1] < CAP:
            p = v - 1
        else:
            top = min(deepest, CAP - 1)
            p = lastAt[(h >> 8) % (top + 1)]
        par[v] = p; dep[v] = dep[p] + 1
    lastAt[dep[v]] = v; deepest = max(deepest, dep[v])
    h2 = h32(h ^ 0x5bd1e995)
    r = (h2 >> 2) & 7
    fit = 12 if r < 5 else 4 if r == 5 else 8 if r == 6 else 0
    bits[v] = 1 | (h2 & 2) | fit
    fixed[v] = (16 + (h2 >> 5) % 200, 16 + (h2 >> 13) % 60)
    pg[v] = ((h2 >> 21) % 5, (h2 >> 25) % 7)
kids = [[] for _ in range(N)]
for v in range(1, N): kids[par[v]].append(v)
width = [0]*(deepest+1)
for v in range(N): width[dep[v]] += 1
unknown = [len(kids[v]) > 0 and (bits[v] & 12) != 0 for v in range(N)]
# jumping rounds, as the passes do them
done = [not u for u in unknown]; hasfn = [False]*N; waiting=[0]*N; last=[0]*N; on=[NO]*N; fresh=[False]*N
for v in range(1, N):
    p = par[v]
    if unknown[p] and unknown[v]: waiting[p] += 1; last[p] ^= v
full = 0
while True:
    left = 0
    for v in range(N):
        if done[v]: continue
        if waiting[v] == 0: done[v] = True; fresh[v] = True
        else:
            if waiting[v] == 1 and not hasfn[v]: hasfn[v] = True; on[v] = last[v]
            left += 1
    if left == 0: break
    full += 1
    nxt = {}
    for v in range(N):
        if hasfn[v] and not done[v]:
            u = on[v]
            if done[u]: nxt[v] = ('s', None)
            elif hasfn[u]: nxt[v] = ('j', on[u])
    for v, (k, o) in nxt.items():
        if k == 's': done[v] = True; fresh[v] = True
        else: on[v] = o
    for v in range(N):
        if fresh[v]:
            fresh[v] = False
            p = par[v]
            if p != NO and unknown[p] and not hasfn[p]: waiting[p] -= 1; last[p] ^= v
assert all(done)
open(out, 'w').write(f"""// Made by make_size.py: the tree's size and shape, and how many
// rounds sizing it by jumping takes.
static const uint N = {N};
static const uint CAP = {CAP};
static const uint DEPTH = {deepest};
static const uint MAXW = {max(width)};
static const uint FULL = {full};
static const uint SEED = {SEED};
""")
print(N, CAP, 'depth', deepest, 'levels', deepest+1, 'widest', max(width), 'jump rounds', full + 1, 'parents', sum(1 for k in kids if k), 'fitting', sum(unknown))
