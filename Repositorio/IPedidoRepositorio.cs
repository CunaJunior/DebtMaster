using Analise.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Analise.Repositorio
{
    public interface IPedidoRepositorio
    {
        Task<List<PedidoModel>> BuscarTodosAsync();
        Task<PedidoModel?> BuscarPorIdAsync(int id);
        Task<PedidoModel> AdicionarAsync(PedidoModel pedido);
        Task<PedidoModel> AtualizarAsync(PedidoModel pedido);
    }
}