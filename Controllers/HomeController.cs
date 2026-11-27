using Analise.Data;
using Analise.Filters;
using Analise.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Analise.Controllers
{
    [PaginaParaUsuarioLogado]
    public class HomeController : Controller
    {
        private readonly BancoContext _context;

        public HomeController(BancoContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }
        [HttpGet]
        public IActionResult Ajuda()
        {
            return View();
        }
        public async Task<IActionResult> Index()
        {
            var usuarioId = HttpContext.Session.GetInt32("UsuarioId");
            var usuario = usuarioId.HasValue
                ? await _context.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == usuarioId.Value)
                : null;

            var hoje = DateTime.Today;
            var limite30Dias = hoje.AddDays(30);

            var pedidos = await _context.Pedidos
                .AsNoTracking()
                .Include(p => p.Entidade)
                .OrderByDescending(p => p.Id)
                .ToListAsync();

            var pedidosVigentes = pedidos
                .Where(p => p.ValorVigente > 0m && p.EstadoId != 5)
                .ToList();

            var idsVigentes = pedidosVigentes.Select(p => p.Id).ToHashSet();

            var amortizacoes = await _context.Amortizacoes
                .AsNoTracking()
                .Include(a => a.Pedido)
                    .ThenInclude(p => p.Entidade)
                .Where(a => idsVigentes.Contains(a.PedidoId))
                .OrderBy(a => a.Vencimento)
                .ToListAsync();

            // 1. KPIs principais da Gestão de Dívidas
            decimal totalContraido = pedidos.Sum(p => p.Valor);
            decimal pagoAteData = pedidos.Sum(p => p.ValorPago);
            decimal dividaVigente = pedidosVigentes.Sum(p => Math.Max(0m, p.ValorVigente));

            // Parcelas vencidas e não quitadas (sem juros de mora/multas)
            var parcelasEmAtraso = amortizacoes
                .Where(a => a.Vencimento.Date < hoje && a.TotalPorPagar > 0)
                .OrderBy(a => a.Vencimento)
                .ToList();

            decimal emAtraso = parcelasEmAtraso.Sum(a => Math.Max(0m, a.TotalPorPagar));

            // Próximos vencimentos nos próximos 30 dias
            var parcelasProximas30Dias = amortizacoes
                .Where(a => a.Vencimento.Date >= hoje && a.Vencimento.Date <= limite30Dias && a.TotalPorPagar > 0)
                .OrderBy(a => a.Vencimento)
                .ToList();

            decimal proximos30Dias = parcelasProximas30Dias.Sum(a => Math.Max(0m, a.TotalPorPagar));

            // Notificações / prestações que vencem hoje
            var prestacoesVencemHoje = amortizacoes
                .Where(a => a.Vencimento.Date == hoje && a.TotalPorPagar > 0)
                .ToList();

            // 2. Gráfico: Dívidas por Modalidade / Categoria (apenas vigentes)
            var porModalidade = pedidosVigentes
                .GroupBy(p => p.TipoPrestacao)
                .Select(g => new
                {
                    Label = g.Key switch
                    {
                        TipoPrestacaoDividaEnum.ParcelaUnica => "Parcela Única",
                        TipoPrestacaoDividaEnum.PrestacoesFixas => "Prestações Fixas",
                        TipoPrestacaoDividaEnum.JuroMensalSaldoDevedor => "Juro s/ Capital Remanescente",
                        _ => "Outros"
                    },
                    Valor = g.Sum(x => Math.Max(0m, x.ValorVigente))
                })
                .ToList();

            ViewBag.OperacoesChaveLabels = JsonSerializer.Serialize(porModalidade.Select(x => x.Label));
            ViewBag.OperacoesChaveValores = JsonSerializer.Serialize(porModalidade.Select(x => x.Valor));

            // 3. Gráfico: Evolução das Dívidas por mês de vencimento (apenas vigentes)
            var evolucaoDividas = amortizacoes
                .Where(a => a.TotalPorPagar > 0)
                .GroupBy(a => new { a.Vencimento.Year, a.Vencimento.Month })
                .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
                .Select(g => new
                {
                    Mes = new DateTime(g.Key.Year, g.Key.Month, 1).ToString("MMM/yy"),
                    Valor = g.Sum(x => Math.Max(0m, x.TotalPorPagar))
                })
                .ToList();

            ViewBag.CarteiraLabels = JsonSerializer.Serialize(evolucaoDividas.Select(x => x.Mes));
            ViewBag.CarteiraValores = JsonSerializer.Serialize(evolucaoDividas.Select(x => x.Valor));

            // 4. Preencher ViewBags para os cards, tabela e lembretes
            ViewBag.UsuarioId = usuarioId;
            ViewBag.Perfil = usuario?.Perfil;

            ViewBag.TotalContraido = totalContraido;
            ViewBag.TotalDividas = dividaVigente;
            ViewBag.TotalPagoAteData = pagoAteData;
            ViewBag.CarteiraVigente = dividaVigente;
            ViewBag.CarteiraEmMora = emAtraso;
            ViewBag.ProximosVencimentos30Dias = proximos30Dias;

            ViewBag.PrestacoesHoje = prestacoesVencemHoje;
            ViewBag.TotalNotificacoesHoje = prestacoesVencemHoje.Count + parcelasEmAtraso.Count;

            ViewBag.VencimentosProximos = parcelasProximas30Dias.Take(5).ToList();
            ViewBag.PagamentosPendentes = parcelasEmAtraso.Take(5).ToList();
            ViewBag.ListaDividasDashboard = pedidosVigentes.Take(5).ToList();

            return View();
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}