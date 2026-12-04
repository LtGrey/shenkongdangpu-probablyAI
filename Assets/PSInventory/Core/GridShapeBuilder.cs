using System;
using System.Collections.Generic;

namespace PSInventory.Core
{
    /// <summary>
    /// 形状构造器。对应原游戏 GridShapeBuilder（345 行）。
    /// 原版还带像素级取样、边缘描边工具；这里只保留背包用得到的三件事：
    /// 从字符画建形状、克隆、套用位置/旋转/翻转。
    /// </summary>
    public sealed class GridShapeBuilder
    {
        private readonly GridShape shape;

        public GridShapeBuilder(int width, int height)
        {
            shape = new GridShape(width, height);
        }

        /// <summary>
        /// 从字符画建形状：'1' = 实体，'2' = 第二材质，其它（'0' '.' ' '）= 空。
        /// 注意方向：这里 '1' 是「占格」，容器轮廓里 '1' 是「墙」——两者都在 data 里表现为 1，
        /// 语义由使用方决定（见 GameGridInventory.CanPlace 的谓词）。
        /// </summary>
        public GridShapeBuilder(params string[] rows)
        {
            int h = rows.Length;
            int w = 0;
            for (int i = 0; i < h; i++) if (rows[i].Length > w) w = rows[i].Length;

            shape = new GridShape(w, h);
            for (int y = 0; y < h; y++)
            {
                string row = rows[y];
                for (int x = 0; x < w; x++)
                {
                    if (x >= row.Length) continue;
                    char c = row[x];
                    if (c >= '1' && c <= '9') shape.data[y * w + x] = (byte)(c - '0');
                }
            }
        }

        public GridShapeBuilder(GridShape source)
        {
            shape = source.Clone();
        }

        public GridShapeBuilder SetPosition(int x, int y)
        {
            shape.minX = x;
            shape.minY = y;
            return this;
        }

        public GridShapeBuilder SetRotation(int orientation)
        {
            shape.orientation = ((orientation % 4) + 4) % 4;
            return this;
        }

        public GridShapeBuilder SetFlip(bool flipped)
        {
            shape.flipped = flipped;
            return this;
        }

        /// <summary>把另一个形状的位置/旋转/翻转套到当前数据上（原版 SetTransform 的用法）。</summary>
        public GridShapeBuilder SetTransform(GridShape transformSource)
        {
            if (transformSource == null) return this;
            shape.minX = transformSource.minX;
            shape.minY = transformSource.minY;
            shape.orientation = transformSource.orientation;
            shape.flipped = transformSource.flipped;
            return this;
        }

        public GridShapeBuilder SetTransform(int x, int y, bool flipped, int orientation)
        {
            shape.minX = x;
            shape.minY = y;
            shape.flipped = flipped;
            shape.orientation = ((orientation % 4) + 4) % 4;
            return this;
        }

        public GridShapeBuilder SetOutside(byte value)
        {
            shape.outside = value;
            return this;
        }

        /// <summary>整格填充（做矩形轮廓时用）。</summary>
        public GridShapeBuilder Fill(byte value)
        {
            for (int i = 0; i < shape.data.Length; i++) shape.data[i] = value;
            return this;
        }

        public GridShapeBuilder SetCell(int localX, int localY, byte value)
        {
            if (localX < 0 || localX >= shape.width || localY < 0 || localY >= shape.height) return this;
            shape.data[localY * shape.width + localX] = value;
            return this;
        }

        public GridShape Build()
        {
            return shape;
        }

        public GridShapeBuilder Clone()
        {
            return new GridShapeBuilder(shape);
        }

        /// <summary>导出成字符画，方便调试和存档。</summary>
        public static string[] ToRows(GridShape s)
        {
            var rows = new string[s.height];
            for (int y = 0; y < s.height; y++)
            {
                var chars = new char[s.width];
                for (int x = 0; x < s.width; x++)
                {
                    byte v = s.data[y * s.width + x];
                    chars[x] = (char)('0' + v);
                }
                rows[y] = new string(chars);
            }
            return rows;
        }

        /// <summary>从字符画直接建形状：'1' = 占格。物品定义表用这个。</summary>
        public static GridShape Shape(params string[] rows)
        {
            return new GridShapeBuilder(rows).Build();
        }

        /// <summary>常用的矩形轮廓：全部可放（0），四边为墙（1）。</summary>
        public static GridShape RectFrame(int width, int height, int borderThickness = 0)
        {
            var s = new GridShape(width, height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool onBorder = borderThickness > 0 &&
                                    (x < borderThickness || y < borderThickness ||
                                     x >= width - borderThickness || y >= height - borderThickness);
                    s.data[y * width + x] = onBorder ? (byte)1 : (byte)0;
                }
            }
            return s;
        }
    }
}
