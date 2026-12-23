using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.Assets
{
    internal static class NativeMeshCopy
    {
        public static Mesh Read(Mesh stock)
        {
            if (stock.isReadable) return Object.Instantiate(stock);
            if (!SystemInfo.supportsAsyncGPUReadback)
                throw new InvalidDataException("Graphics device cannot read the stock mesh: " + stock.name);

            var mesh = new Mesh { indexFormat = stock.indexFormat, bounds = stock.bounds };
            try
            {
                mesh.SetVertexBufferParams(stock.vertexCount, stock.GetVertexAttributes());
                for (int stream = 0; stream < stock.vertexBufferCount; stream++)
                {
                    using var buffer = stock.GetVertexBuffer(stream);
                    var data = ReadBuffer(buffer);
                    mesh.SetVertexBufferData(data, 0, 0, data.Length, stream);
                }
                using (var buffer = stock.GetIndexBuffer())
                {
                    var data = ReadBuffer(buffer);
                    int indexSize = stock.indexFormat == IndexFormat.UInt16 ? 2 : 4;
                    mesh.SetIndexBufferParams(data.Length / indexSize, stock.indexFormat);
                    mesh.SetIndexBufferData(data, 0, 0, data.Length);
                }
                mesh.subMeshCount = stock.subMeshCount;
                for (int i = 0; i < stock.subMeshCount; i++)
                    mesh.SetSubMesh(i, stock.GetSubMesh(i), MeshUpdateFlags.DontRecalculateBounds);
                return mesh;
            }
            catch
            {
                Object.Destroy(mesh);
                throw;
            }
        }

        static byte[] ReadBuffer(GraphicsBuffer buffer)
        {
            var request = AsyncGPUReadback.Request(buffer);
            request.WaitForCompletion();
            if (request.hasError) throw new IOException("Could not read the stock graphics buffer");
            return request.GetData<byte>().ToArray();
        }
    }
}
