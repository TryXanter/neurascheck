using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
namespace NeurasSS
{
    internal class IconBuilder
    {
        public static void Main()
        {
            int[] sizes={16,20,24,32,40,48,64,96,128,256};
            var images=new List<byte[]>();
            foreach(int size in sizes)
            {
                using(var image=Brand.Avatar(size))
                using(var memory=new MemoryStream())
                { image.Save(memory,ImageFormat.Png); images.Add(memory.ToArray()); }
            }
            using(var target=new BinaryWriter(File.Create("Neuras21.ico")))
            {
                target.Write((ushort)0);target.Write((ushort)1);target.Write((ushort)sizes.Length);
                int offset=6+sizes.Length*16;
                for(int i=0;i<sizes.Length;i++)
                {
                    target.Write((byte)sizes[i]);target.Write((byte)sizes[i]);
                    target.Write((ushort)0);target.Write((ushort)1);target.Write((ushort)32);
                    target.Write(images[i].Length);target.Write(offset);offset+=images[i].Length;
                }
                foreach(var image in images) target.Write(image);
            }
        }
    }
}
