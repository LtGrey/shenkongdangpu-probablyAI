using System;

namespace PSInventory.Core
{
    /// <summary>
    /// 形状位图。对应原游戏 GridShape（265 行）。
    ///
    /// 三个要点，和原版逐条对齐：
    ///  1. 像素值 0 = 空，1 = 实体，2 = 第二材质（原版留的通道）；
    ///  2. 位置不是数组索引，而是 minX/minY；
    ///  3. 旋转/翻转不改 data，只改 orientation/flipped，读写时做坐标映射。
    /// </summary>
    public sealed class GridShape
    {
        public byte[] data;
        public int width;
        public int height;

        /// <summary>左上角在容器坐标系里的位置，允许为负。</summary>
        public int minX;
        public int minY;

        /// <summary>0..3，每级 90°。</summary>
        public int orientation;
        public bool flipped;

        /// <summary>越界时 Get 返回的值。容器设为 1，等于"外面全是墙"。</summary>
        public byte outside;

        public int globalWidth { get { return orientation % 2 == 0 ? width : height; } }
        public int globalHeight { get { return orientation % 2 == 0 ? height : width; } }
        public int maxX { get { return minX + globalWidth - 1; } }
        public int maxY { get { return minY + globalHeight - 1; } }

        public GridShape() { }

        public GridShape(int width, int height, byte fill = 0)
        {
            this.width = width;
            this.height = height;
            data = new byte[width * height];
            if (fill != 0)
            {
                for (int i = 0; i < data.Length; i++) data[i] = fill;
            }
        }

        public GridShape Clone()
        {
            var s = new GridShape
            {
                width = width,
                height = height,
                data = (byte[])data.Clone(),
                minX = minX,
                minY = minY,
                orientation = orientation,
                flipped = flipped,
                outside = outside,
            };
            return s;
        }

        public GridShape SetPosition(int x, int y)
        {
            minX = x;
            minY = y;
            return this;
        }

        public GridShape SetTransform(int x, int y, bool flip, int ori)
        {
            minX = x;
            minY = y;
            flipped = flip;
            orientation = ((ori % 4) + 4) % 4;
            return this;
        }

        public GridShape SetOutside(byte value)
        {
            outside = value;
            return this;
        }

        /// <summary>读局部格。越界返回 outside。</summary>
        public byte GetLocal(int lx, int ly)
        {
            if (lx < 0 || lx >= width || ly < 0 || ly >= height) return outside;
            return data[ly * width + lx];
        }

        /// <summary>原版 GetOutsideBounds()：读 (-1,-1) 拿到 outside。</summary>
        public byte GetOutsideBounds()
        {
            return GetLocal(-1, -1);
        }

        /// <summary>全局格 → 局部格（先逆旋转，再逆翻转）。</summary>
        public void InverseTransform(int gx, int gy, out int lx, out int ly)
        {
            int x = gx - minX;
            int y = gy - minY;
            switch (orientation)
            {
                case 1: lx = y; ly = height - 1 - x; break;
                case 2: lx = width - 1 - x; ly = height - 1 - y; break;
                case 3: lx = width - 1 - y; ly = x; break;
                default: lx = x; ly = y; break;
            }
            if (flipped) lx = width - 1 - lx;
        }

        /// <summary>局部格 → 全局格。</summary>
        public void ForwardTransform(int lx, int ly, out int gx, out int gy)
        {
            if (flipped) lx = width - 1 - lx;
            int rx, ry;
            switch (orientation)
            {
                case 1: rx = height - 1 - ly; ry = lx; break;
                case 2: rx = width - 1 - lx; ry = height - 1 - ly; break;
                case 3: rx = ly; ry = width - 1 - lx; break;
                default: rx = lx; ry = ly; break;
            }
            gx = minX + rx;
            gy = minY + ry;
        }

        public byte Get(int gx, int gy)
        {
            int lx, ly;
            InverseTransform(gx, gy, out lx, out ly);
            return GetLocal(lx, ly);
        }

        /// <summary>遍历占用格（全局坐标）。值为 0 的跳过。</summary>
        public void ForEachCell(Action<int, int> action)
        {
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (data[y * width + x] == 0) continue;
                    int gx, gy;
                    ForwardTransform(x, y, out gx, out gy);
                    action(gx, gy);
                }
            }
        }

        public int CellCount()
        {
            int n = 0;
            for (int i = 0; i < data.Length; i++) if (data[i] != 0) n++;
            return n;
        }

        private bool BoundsOverlap(GridShape other)
        {
            return maxX >= other.minX && minX <= other.maxX
                && maxY >= other.minY && minY <= other.maxY;
        }

        /// <summary>
        /// 两个形状是否有碰撞格。
        /// 原版默认谓词是「同值且非零」——注意不是「双方非零」，
        /// 所以 1 和 2 两种材质互不碰撞。
        /// </summary>
        public bool Intersects(GridShape other, Func<byte, byte, bool> condition = null)
        {
            if (condition == null) condition = (b, o) => b > 0 && b == o;
            if (!BoundsOverlap(other))
            {
                return condition(GetOutsideBounds(), other.GetOutsideBounds());
            }
            int sx = Math.Max(minX, other.minX), ex = Math.Min(maxX, other.maxX);
            int sy = Math.Max(minY, other.minY), ey = Math.Min(maxY, other.maxY);
            for (int y = sy; y <= ey; y++)
            {
                for (int x = sx; x <= ex; x++)
                {
                    if (condition(Get(x, y), other.Get(x, y))) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 本形状的每一格是否都满足 condition（空格也过谓词，默认 0 直接通过）。
        /// 放进容器时传 (itemCell, invCell) => itemCell != 1 || invCell == 0。
        /// </summary>
        public bool FullyIntersects(GridShape other, Func<byte, byte, bool> condition = null)
        {
            if (condition == null) condition = (b, o) => b == 0 || b == o;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (!condition(Get(x, y), other.Get(x, y))) return false;
                }
            }
            return true;
        }

        public override string ToString()
        {
            return string.Format("GridShape {0}x{1} @({2},{3}) ori{4}{5} cells={6}",
                width, height, minX, minY, orientation, flipped ? " flip" : "", CellCount());
        }
    }
}
