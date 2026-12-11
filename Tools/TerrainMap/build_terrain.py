"""
Builds Content/zones/<zone>/terrain.bin from the client's world map (system/maps): the colour tiles of the in-game
world map (worldmapchunks, finest level, 512 m each) are put together and every 4 m cell is classed by its colour:
0 water, 1 grass / open land, 2 forest, 3 sand / desert / beach, 4 rock / town / other, 255 nothing.

    python build_terrain.py <maps folder> <zone id> <cube face> <out folder>
    python build_terrain.py "C:/Program Files (x86)/Steam/steamapps/common/Firefall/system/maps" 448 1 ../../UdpHosts/GameServer/Content/zones/448

A tile's file number is its quadtree address on the cube face, 2 bits per level, lowest first (bit 0 x, bit 1 y):
at level 11 that gives the 512 m chunk of the face, the same as the gtchunk names. The world position comes from
ChunkOriginCalculator: chunk x is at (x - maxX + centerX) * 512, its middle; for Coral Forest maxX 248, maxY 921,
center (4, 3.5). Needs numpy and opencv-python.
"""
import gzip, re, struct, sys, zlib
import cv2
import numpy as np

CELL = 4                     # metres per cell
FRAMES = {448: (248, 921, 4.0, 3.5)}   # zone: maxX, maxY, centerX, centerY (ChunkOriginCalculator)


def dxt5_colour(buf, w, h):
    b = np.frombuffer(buf[:w * h], np.uint8).reshape(-1, 16)[:, 8:]
    c0 = b[:, 0].astype(np.uint16) | (b[:, 1].astype(np.uint16) << 8)
    c1 = b[:, 2].astype(np.uint16) | (b[:, 3].astype(np.uint16) << 8)

    def rgb(c):
        return np.stack([((c >> 11) & 31) * 255 // 31, ((c >> 5) & 63) * 255 // 63, (c & 31) * 255 // 31], -1).astype(np.int32)

    p0, p1 = rgb(c0), rgb(c1)
    pal = np.stack([p0, p1, (2 * p0 + p1) // 3, (p0 + 2 * p1) // 3], 1)
    bits = b[:, 4].astype(np.uint32) | (b[:, 5].astype(np.uint32) << 8) | (b[:, 6].astype(np.uint32) << 16) | (b[:, 7].astype(np.uint32) << 24)
    idx = np.stack([(bits >> (2 * k)) & 3 for k in range(16)], 1).astype(np.int64)
    px = np.take_along_axis(pal, idx[:, :, None].repeat(3, 2), 1)
    return px.reshape(h // 4, w // 4, 4, 4, 3).transpose(0, 2, 1, 3, 4).reshape(h, w, 3).astype(np.uint8)


def colour_section(path):
    data = open(path, 'rb').read()
    raw = zlib.decompress(data[data.find(b'\x78\x9c'):])
    pos = 0
    while pos + 12 <= len(raw):
        kind = int.from_bytes(raw[pos:pos + 4], 'little')
        size = int.from_bytes(raw[pos + 8:pos + 12], 'little')
        if kind == 10:
            return raw[pos + 12:pos + 12 + size]
        pos += 12 + size
    raise ValueError(f'no colour in {path}')


def address(code, level):
    x = y = 0
    for d in range(level):
        q = (code >> (2 * d)) & 3
        x, y = x * 2 + (q & 1), y * 2 + (q >> 1)
    return x, y


def main(maps, zone, face, out):
    index = open(f'{maps}/{zone}.worldDir', 'rb').read()
    codes = sorted({int(c) for c in re.findall(rb'%d_11_(\d{10})_opt\.worldMap' % face, index)})
    chunks = {address(c, 11): c for c in codes}
    xs = [x for x, _ in chunks]; ys = [y for _, y in chunks]
    x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
    image = np.zeros(((y1 - y0 + 1) * 512, (x1 - x0 + 1) * 512, 3), np.uint8)
    for (x, y), code in chunks.items():
        tile = dxt5_colour(colour_section(f'{maps}/worldmapchunks/{face}_11_{code:010d}_opt.worldMap'), 512, 512)[::-1]
        row, col = (y1 - y) * 512, (x - x0) * 512
        image[row:row + 512, col:col + 512] = tile

    # Classes by colour (RGB), on a slightly blurred image
    blur = cv2.GaussianBlur(image, (0, 0), 3)
    r, g, b = [blur[:, :, i].astype(int) for i in range(3)]
    lum = (r + g + b) / 3
    classes = np.full(r.shape, 4, np.uint8)
    water = (b - r > 16) & (b >= g - 3)
    classes[(~water) & (g >= r - 6) & (g > b + 8) & (lum >= 62)] = 1
    classes[(~water) & (g >= r - 2) & (g > b + 4) & (lum < 62)] = 2
    classes[(~water) & (r > g + 6) & (g > b + 6) & (lum >= 70)] = 3
    classes[water] = 0
    classes[np.maximum(np.maximum(r, g), b) < 6] = 255
    cells = cv2.resize(classes, (classes.shape[1] // CELL, classes.shape[0] // CELL), interpolation=cv2.INTER_NEAREST)
    kernel = np.ones((3, 3), np.uint8)
    wet = cv2.morphologyEx(cv2.morphologyEx((cells == 0).astype(np.uint8), cv2.MORPH_OPEN, kernel), cv2.MORPH_CLOSE, kernel)
    cells[(cells == 0) & (wet == 0)] = 4
    cells[(wet == 1) & (cells != 255)] = 0

    max_x, max_y, cx, cy = FRAMES[zone]
    west = (x0 - max_x + cx) * 512 - 256
    north = (y1 - max_y + cy) * 512 + 256
    h, w = cells.shape
    with gzip.open(f'{out}/terrain.bin', 'wb') as f:
        f.write(b'TERR' + struct.pack('<iifff', w, h, west, north, CELL) + cells.tobytes())
    cv2.imwrite(f'{zone}_map.jpg', image[:, :, ::-1], [cv2.IMWRITE_JPEG_QUALITY, 85])   # the world map put together, to look at
    print(f'zone {zone}: {w}x{h} cells of {CELL} m from x {west} y {north}, water {np.mean(cells == 0):.0%}')


if __name__ == '__main__':
    main(sys.argv[1], int(sys.argv[2]), int(sys.argv[3]), sys.argv[4])
