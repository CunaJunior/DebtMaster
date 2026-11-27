using Analise.Data;
using Analise.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Analise.Repositorio
{
    public class PedidoRepositorio : IPedidoRepositorio
    {
        private readonly BancoContext _bancoContext;

        public PedidoRepositorio(BancoContext bancoContext)
        {
            _bancoContext = bancoContext;
        }

        public async Task<List<PedidoModel>> BuscarTodosAsync()
        {
            return await _bancoContext.Pedidos
                .Include(p => p.Entidade)
                .Include(p => p.Usuario)
                .OrderByDescending(p => p.Id)
                .ToListAsync();
        }

        public async Task<PedidoModel?> BuscarPorIdAsync(int id)
        {
            var pedido = await _bancoContext.Pedidos
                .Include(p => p.Entidade)
                .Include(p => p.Usuario)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (pedido != null)
            {
                pedido.PlanoAmortizacao = await _bancoContext.Amortizacoes
                    .Where(a => a.PedidoId == pedido.Id)
                    .OrderBy(a => a.NR)
                    .ToListAsync();
            }

            return pedido;
        }

        public async Task<PedidoModel> AdicionarAsync(PedidoModel pedido)
        {
            await _bancoContext.Pedidos.AddAsync(pedido);
            await _bancoContext.SaveChangesAsync();
            return pedido;
        }

        public async Task<PedidoModel> AtualizarAsync(PedidoModel pedido)
        {
            _bancoContext.Pedidos.Update(pedido);
            await _bancoContext.SaveChangesAsync();
            return pedido;
        }
    }
}