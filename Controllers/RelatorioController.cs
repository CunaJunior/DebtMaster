using Analise.Data;
using Analise.Filters;
using Analise.Helper;
using Analise.Models;
using Analise.Repositorio;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Analise.Controllers
{
    [PaginaParaUsuarioLogado]
    public class RelatorioController : Controller
    {
        private readonly IPedidoRepositorio _pedidoRepositorio;
        private readonly IEntidadeRepositorio _entidadeRepositorio;
        private readonly BancoContext _bancoContext;
        private readonly ISessao _sessao;
        private readonly IWebHostEnvironment _webHostEnvironment;

        public RelatorioController(
            IPedidoRepositorio pedidoRepositorio,
            IEntidadeRepositorio entidadeRepositorio,
            BancoContext bancoContext,
            ISessao sessao,
            IWebHostEnvironment webHostEnvironment)
        {
            _webHostEnvironment = webHostEnvironment;
            _pedidoRepositorio = pedidoRepositorio;
            _entidadeRepositorio = entidadeRepositorio;
            _bancoContext = bancoContext;
            _sessao = sessao;
        }

        [HttpGet]
        public async Task<IActionResult> Index(
            string tipoRelatorio = "Vigentes",
            DateTime? dataInicial = null,
            DateTime? dataFinal = null,
            int? entidadeId = null)
        {
            if (_sessao.BuscarSessaoDoUsuario() == null)
            {
                return RedirectToAction("Index", "Login");
            }

            try
            {
                if (dataInicial.HasValue && dataFinal.HasValue && dataInicial.Value > dataFinal.Value)
                {
                    var temp = dataInicial;
                    dataInicial = dataFinal;
                    dataFinal = temp;
                }

                var pedidos = await _pedidoRepositorio.BuscarTodosAsync() ?? new List<PedidoModel>();
                var todasEntidades = _entidadeRepositorio.BuscarTodos() ?? new List<EntidadeModel>();

                ViewBag.ListaEntidades = todasEntidades
                    .GroupBy(e => e.Id)
                    .Select(g => g.First())
                    .OrderBy(e => e.Nome)
                    .ToList();

                ViewBag.FiltroEntidadeId = entidadeId;
                ViewBag.FiltroDataInicial = dataInicial?.ToString("yyyy-MM-dd");
                ViewBag.FiltroDataFinal = dataFinal?.ToString("yyyy-MM-dd");
                ViewBag.RelatorioTipo = tipoRelatorio;

                // Dívidas filtradas por credor e data de registo
                var pedidosFiltrados = pedidos.AsEnumerable();
                if (entidadeId.HasValue && entidadeId.Value > 0)
                {
                    pedidosFiltrados = pedidosFiltrados.Where(p => p.EntidadeId == entidadeId.Value);
                }
                if (dataInicial.HasValue)
                {
                    pedidosFiltrados = pedidosFiltrados.Where(p => p.DataCadastro.Date >= dataInicial.Value.Date);
                }
                if (dataFinal.HasValue)
                {
                    pedidosFiltrados = pedidosFiltrados.Where(p => p.DataCadastro.Date <= dataFinal.Value.Date);
                }

                var listaFiltrada = pedidosFiltrados.OrderByDescending(p => p.Id).ToList();
                ViewBag.Vigentes = listaFiltrada.Where(p => p.ValorVigente > 0m).ToList();
                ViewBag.Liquidados = listaFiltrada.Where(p => p.ValorVigente <= 0m).ToList();

                // Prestações / amortizações
                var hoje = DateTime.Today;
                var queryAmortizacoes = _bancoContext.Amortizacoes
                    .AsNoTracking()
                    .Include(a => a.Pedido)
                        .ThenInclude(p => p.Entidade)
                    .AsEnumerable();

                if (entidadeId.HasValue && entidadeId.Value > 0)
                {
                    queryAmortizacoes = queryAmortizacoes.Where(a => a.Pedido?.EntidadeId == entidadeId.Value);
                }
                if (dataInicial.HasValue)
                {
                    queryAmortizacoes = queryAmortizacoes.Where(a => a.Vencimento.Date >= dataInicial.Value.Date);
                }
                if (dataFinal.HasValue)
                {
                    queryAmortizacoes = queryAmortizacoes.Where(a => a.Vencimento.Date <= dataFinal.Value.Date);
                }

                ViewBag.VencimentosProximos = queryAmortizacoes
                    .Where(a => a.TotalPorPagar > 0m && a.Vencimento.Date >= hoje)
                    .OrderBy(a => a.Vencimento)
                    .ToList();

                ViewBag.PagamentosPendentes = queryAmortizacoes
                    .Where(a => a.TotalPorPagar > 0m && a.Vencimento.Date < hoje)
                    .OrderBy(a => a.Vencimento)
                    .ToList();

                ViewBag.PagamentosFeitos = queryAmortizacoes
                    .Where(a => a.PrestacaoPago > 0m || a.TotalPorPagar <= 0m)
                    .OrderByDescending(a => a.DataPagamento ?? a.Vencimento)
                    .ToList();

                // Credores
                var clientesQuery = todasEntidades.AsEnumerable();
                if (entidadeId.HasValue && entidadeId.Value > 0)
                {
                    clientesQuery = clientesQuery.Where(c => c.Id == entidadeId.Value);
                }
                if (dataInicial.HasValue)
                {
                    clientesQuery = clientesQuery.Where(c => c.DataCadastro.Date >= dataInicial.Value.Date);
                }
                if (dataFinal.HasValue)
                {
                    clientesQuery = clientesQuery.Where(c => c.DataCadastro.Date <= dataFinal.Value.Date);
                }
                ViewBag.Clientes = clientesQuery.OrderBy(c => c.Nome).ToList();

                // Extrato Externo
                var queryMovimentos = _bancoContext.MovimentosExternos
                    .AsNoTracking()
                    .Include(m => m.Entidade)
                    .AsEnumerable();

                if (entidadeId.HasValue && entidadeId.Value > 0)
                {
                    queryMovimentos = queryMovimentos.Where(m => m.EntidadeId == entidadeId.Value);
                }
                if (dataInicial.HasValue)
                {
                    queryMovimentos = queryMovimentos.Where(m => m.DataCadastro.Date >= dataInicial.Value.Date);
                }
                if (dataFinal.HasValue)
                {
                    queryMovimentos = queryMovimentos.Where(m => m.DataCadastro.Date <= dataFinal.Value.Date);
                }
                ViewBag.MovimentosExternos = queryMovimentos.OrderByDescending(m => m.DataCadastro).ToList();
            }
            catch (Exception ex)
            {
                TempData["MensagemErro"] = $"Erro ao gerar relatórios: {ex.Message}";

                ViewBag.Vigentes = new List<PedidoModel>();
                ViewBag.Liquidados = new List<PedidoModel>();
                ViewBag.VencimentosProximos = new List<AmortizacaoModel>();
                ViewBag.PagamentosPendentes = new List<AmortizacaoModel>();
                ViewBag.PagamentosFeitos = new List<AmortizacaoModel>();
                ViewBag.MovimentosExternos = new List<MovimentoExternoModel>();
                ViewBag.Clientes = new List<EntidadeModel>();
                ViewBag.ListaEntidades = new List<EntidadeModel>();
            }

            return View();
        }

        [HttpGet]
        public async Task<IActionResult> GerarCarteiraPdf(
            string tipoRelatorio = "Vigentes",
            DateTime? dataInicial = null,
            DateTime? dataFinal = null,
            int? entidadeId = null)
        {
            tipoRelatorio ??= "Vigentes";
            var culturaPt = new CultureInfo("pt-PT");

            var usuarioSessao = _sessao.BuscarSessaoDoUsuario();
            string nomeUsuarioProcessamento = usuarioSessao?.Nome ?? usuarioSessao?.Login ?? "Administrador";

            if (dataInicial.HasValue && dataFinal.HasValue && dataInicial.Value > dataFinal.Value)
            {
                var temp = dataInicial;
                dataInicial = dataFinal;
                dataFinal = temp;
            }

            string nomeClienteFiltro = "Todos";
            if (entidadeId.HasValue && entidadeId.Value > 0)
            {
                var clienteObj = await _bancoContext.Entidades
                    .AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == entidadeId.Value);
                if (clienteObj != null) nomeClienteFiltro = clienteObj.Nome;
            }

            var queryPedidos = _bancoContext.Pedidos
                .AsNoTracking()
                .Include(p => p.Entidade)
                .AsQueryable();

            if (entidadeId.HasValue && entidadeId.Value > 0)
                queryPedidos = queryPedidos.Where(p => p.EntidadeId == entidadeId.Value);
            if (dataInicial.HasValue)
                queryPedidos = queryPedidos.Where(p => p.DataCadastro.Date >= dataInicial.Value.Date);
            if (dataFinal.HasValue)
                queryPedidos = queryPedidos.Where(p => p.DataCadastro.Date <= dataFinal.Value.Date);

            var queryAmortizacoes = _bancoContext.Amortizacoes
                .AsNoTracking()
                .Include(a => a.Pedido)
                    .ThenInclude(p => p.Entidade)
                .AsQueryable();

            if (entidadeId.HasValue && entidadeId.Value > 0)
                queryAmortizacoes = queryAmortizacoes.Where(a => a.Pedido.EntidadeId == entidadeId.Value);
            if (dataInicial.HasValue)
                queryAmortizacoes = queryAmortizacoes.Where(a => a.Vencimento.Date >= dataInicial.Value.Date);
            if (dataFinal.HasValue)
                queryAmortizacoes = queryAmortizacoes.Where(a => a.Vencimento.Date <= dataFinal.Value.Date);

            List<PedidoModel> listaPedidosFiltro = new();
            List<AmortizacaoModel> listaAmortFiltro = new();
            List<EntidadeModel> listaClientesFiltro = new();
            List<MovimentoExternoModel> listaExtratoExtFiltro = new();

            var hoje = DateTime.Today;

            if (tipoRelatorio == "Vigentes")
            {
                var todosPedidos = await queryPedidos.OrderByDescending(p => p.Id).ToListAsync();
                listaPedidosFiltro = todosPedidos.Where(p => p.ValorVigente > 0m).ToList();
            }
            else if (tipoRelatorio == "Liquidados")
            {
                var todosPedidos = await queryPedidos.OrderByDescending(p => p.Id).ToListAsync();
                listaPedidosFiltro = todosPedidos.Where(p => p.ValorVigente <= 0m).ToList();
            }
            else if (tipoRelatorio == "VencimentosProximos")
            {
                listaAmortFiltro = await queryAmortizacoes
                    .Where(a => a.TotalPorPagar > 0m && a.Vencimento.Date >= hoje)
                    .OrderBy(a => a.Vencimento)
                    .ToListAsync();
            }
            else if (tipoRelatorio == "PagamentosPendentes")
            {
                listaAmortFiltro = await queryAmortizacoes
                    .Where(a => a.TotalPorPagar > 0m && a.Vencimento.Date < hoje)
                    .OrderBy(a => a.Vencimento)
                    .ToListAsync();
            }
            else if (tipoRelatorio == "PagamentosFeitos")
            {
                listaAmortFiltro = await queryAmortizacoes
                    .Where(a => a.PrestacaoPago > 0m || a.TotalPorPagar <= 0m)
                    .OrderByDescending(a => a.DataPagamento ?? a.Vencimento)
                    .ToListAsync();
            }
            else if (tipoRelatorio == "Clientes")
            {
                var cliQuery = (_entidadeRepositorio.BuscarTodos() ?? new List<EntidadeModel>()).AsEnumerable();
                if (entidadeId.HasValue && entidadeId.Value > 0)
                    cliQuery = cliQuery.Where(c => c.Id == entidadeId.Value);
                if (dataInicial.HasValue)
                    cliQuery = cliQuery.Where(c => c.DataCadastro.Date >= dataInicial.Value.Date);
                if (dataFinal.HasValue)
                    cliQuery = cliQuery.Where(c => c.DataCadastro.Date <= dataFinal.Value.Date);
                listaClientesFiltro = cliQuery.OrderBy(c => c.Nome).ToList();
            }
            else if (tipoRelatorio == "ExtratoExterno")
            {
                var extQuery = _bancoContext.MovimentosExternos
                    .AsNoTracking()
                    .Include(m => m.Entidade)
                    .AsQueryable();

                if (entidadeId.HasValue && entidadeId.Value > 0)
                    extQuery = extQuery.Where(m => m.EntidadeId == entidadeId.Value);
                if (dataInicial.HasValue)
                    extQuery = extQuery.Where(m => m.DataCadastro.Date >= dataInicial.Value.Date);
                if (dataFinal.HasValue)
                    extQuery = extQuery.Where(m => m.DataCadastro.Date <= dataFinal.Value.Date);

                listaExtratoExtFiltro = await extQuery.OrderByDescending(m => m.DataCadastro).ToListAsync();
            }

            byte[]? logoBytes = null;
            string caminhoLogo = Path.Combine(_webHostEnvironment.WebRootPath, "images", "logo.png");
            if (System.IO.File.Exists(caminhoLogo))
            {
                logoBytes = System.IO.File.ReadAllBytes(caminhoLogo);
            }

            byte[]? marcaDaguaBytes = null;
            string caminhoMarcaDagua = Path.Combine(_webHostEnvironment.WebRootPath, "images", "MarcaAgua.png");
            if (System.IO.File.Exists(caminhoMarcaDagua))
            {
                marcaDaguaBytes = System.IO.File.ReadAllBytes(caminhoMarcaDagua);
            }

            string tituloRelatorioStr = $"Gestão de Dívidas - {tipoRelatorio}";

            var document = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.MarginTop(20);
                    page.MarginBottom(45);
                    page.MarginLeft(20);
                    page.MarginRight(20);
                    page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(8).FontColor("#172b4d"));

                    page.Footer().AlignCenter().Column(colFooter =>
                    {
                        colFooter.Item().LineHorizontal(1f).LineColor("#b89735");
                        colFooter.Item().PaddingTop(3).Row(row =>
                        {
                            row.RelativeItem().Text(text =>
                            {
                                text.Span("Processado por: ").FontSize(7.5f).Italic().FontColor("#a0aec0");
                                text.Span(nomeUsuarioProcessamento).FontSize(7.5f).Bold().FontColor("#718096");
                            });

                            row.RelativeItem(2).AlignCenter().Text(PadraoTimbradoComponent.RodapeTimbrado).FontSize(7.5f).Bold().FontColor("#079b62");

                            row.RelativeItem().AlignRight().Text(text =>
                            {
                                text.Span($"Data: {DateTime.Now:dd/MM/yyyy HH:mm}").FontSize(7.5f).Italic().FontColor("#a0aec0");
                            });
                        });
                    });

                    page.Content().Layers(layers =>
                    {
                        if (marcaDaguaBytes != null)
                        {
                            layers.Layer().AlignCenter().AlignMiddle().Column(c =>
                            {
                                c.Item().Width(500).Image(marcaDaguaBytes);
                            });
                        }

                        layers.PrimaryLayer().Component(new PadraoTimbradoComponent(
                            tituloRelatorioStr,
                            null,
                            logoBytes,
                            marcaDaguaBytes,
                            conteudo =>
                            {
                                conteudo.Column(col =>
                                {
                                    col.Spacing(8);

                                    col.Item().Background("#f5f7fb").Padding(6).Row(rowFiltros =>
                                    {
                                        string pIni = dataInicial.HasValue ? dataInicial.Value.ToString("dd/MM/yyyy") : "Início";
                                        string pFin = dataFinal.HasValue ? dataFinal.Value.ToString("dd/MM/yyyy") : "Hoje";

                                        rowFiltros.RelativeItem().Text(t =>
                                        {
                                            t.Span("Período Analisado: ").Bold().FontSize(8f);
                                            t.Span($"{pIni} a {pFin}").FontSize(8f);
                                        });

                                        rowFiltros.RelativeItem().AlignRight().Text($"Credor: {nomeClienteFiltro}")
                                            .FontSize(8f).Italic().FontColor("#4a5568");
                                    });

                                    col.Item().PaddingTop(4);

                                    col.Item().Table(table =>
                                    {
                                        if (tipoRelatorio == "Clientes")
                                        {
                                            table.ColumnsDefinition(c =>
                                            {
                                                c.RelativeColumn(3);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2);
                                            });

                                            table.Header(h =>
                                            {
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Credor").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("NUIT").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Contacto").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Data Registo").Bold();
                                            });

                                            foreach (var cli in listaClientesFiltro)
                                            {
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(cli.Nome ?? "N/D").Bold();
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(cli.Nuit ?? "N/D");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(cli.Telefone ?? "N/D");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(cli.DataCadastro.ToString("dd/MM/yyyy"));
                                            }

                                            table.Cell().ColumnSpan(3).Background("#f1f5f9").Padding(4).Text($"TOTAL: {listaClientesFiltro.Count}").Bold();
                                            table.Cell().Background("#f1f5f9").Padding(4).Text("");
                                        }
                                        else if (tipoRelatorio == "ExtratoExterno")
                                        {
                                            table.ColumnsDefinition(c =>
                                            {
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2.5f);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(3.5f);
                                                c.RelativeColumn(2);
                                            });

                                            table.Header(h =>
                                            {
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Data").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Credor").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Tipo").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Descrição").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).AlignRight().Text("Valor").Bold();
                                            });

                                            decimal totalExtratoExt = 0m;
                                            foreach (var m in listaExtratoExtFiltro)
                                            {
                                                bool isDebito = m.Debito > 0m;
                                                decimal valorMov = isDebito ? m.Debito : m.Credito;
                                                totalExtratoExt += isDebito ? -valorMov : valorMov;

                                                string sinalStr = isDebito ? "- " : "+ ";
                                                string valorFormatado = $"{sinalStr}MT {valorMov.ToString("N2", culturaPt)}";
                                                string corValor = isDebito ? "#c53030" : "#079b62";

                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(m.DataCadastro.ToString("dd/MM/yyyy HH:mm"));
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(m.Entidade?.Nome ?? "N/D").Bold();
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(m.TipoOperacao ?? "N/D");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(m.Descricao ?? "N/D");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).AlignRight().Text(valorFormatado).Bold().FontColor(corValor);
                                            }

                                            string sinalTotalExt = totalExtratoExt > 0 ? "+ " : (totalExtratoExt < 0 ? "- " : "");
                                            string totalExtFormatado = $"{sinalTotalExt}MT {Math.Abs(totalExtratoExt).ToString("N2", culturaPt)}";

                                            table.Cell().ColumnSpan(4).Background("#f1f5f9").Padding(4).Text("SALDO LÍQUIDO").Bold();
                                            table.Cell().Background("#f1f5f9").Padding(4).AlignRight().Text(totalExtFormatado).Bold().FontColor("#079b62");
                                        }
                                        else if (tipoRelatorio == "VencimentosProximos" || tipoRelatorio == "PagamentosPendentes" || tipoRelatorio == "PagamentosFeitos")
                                        {
                                            table.ColumnsDefinition(c =>
                                            {
                                                c.RelativeColumn(3);
                                                c.RelativeColumn(1.5f);
                                                c.RelativeColumn(1.5f);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2);
                                            });

                                            table.Header(h =>
                                            {
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Credor").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Ref.").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Prestação").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text(tipoRelatorio == "PagamentosFeitos" ? "Data Pagamento" : "Vencimento").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).AlignRight().Text(tipoRelatorio == "PagamentosFeitos" ? "Valor Pago" : "Por Pagar").Bold();
                                            });

                                            decimal totalAmort = 0m;
                                            foreach (var item in listaAmortFiltro)
                                            {
                                                decimal valorLinha = tipoRelatorio == "PagamentosFeitos"
                                                    ? item.PrestacaoPago
                                                    : Math.Max(0m, item.TotalPorPagar);
                                                totalAmort += valorLinha;

                                                string refStr = item.Pedido?.CRR.HasValue == true
                                                    ? item.Pedido.CRR.Value.ToString("0")
                                                    : $"#{item.PedidoId}";

                                                string dataStr = tipoRelatorio == "PagamentosFeitos"
                                                    ? (item.DataPagamento?.ToString("dd/MM/yyyy") ?? item.Vencimento.ToString("dd/MM/yyyy"))
                                                    : item.Vencimento.ToString("dd/MM/yyyy");

                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(item.Pedido?.Entidade?.Nome ?? "N/D").Bold();
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(refStr);
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text($"#{item.NR}");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(dataStr);
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).AlignRight().Text($"MT {valorLinha.ToString("N2", culturaPt)}").Bold();
                                            }

                                            table.Cell().ColumnSpan(4).Background("#f1f5f9").Padding(4).Text($"TOTAL ({listaAmortFiltro.Count} registos)").Bold();
                                            table.Cell().Background("#f1f5f9").Padding(4).AlignRight().Text($"MT {totalAmort.ToString("N2", culturaPt)}").Bold().FontColor("#079b62");
                                        }
                                        else
                                        {
                                            table.ColumnsDefinition(c =>
                                            {
                                                c.RelativeColumn(3);
                                                c.RelativeColumn(1.5f);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2);
                                                c.RelativeColumn(2);
                                            });

                                            table.Header(h =>
                                            {
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Credor").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("Ref.").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).Text("1.º Vencimento").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).AlignRight().Text("Valor Inicial").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).AlignRight().Text("Valor Pago").Bold();
                                                h.Cell().Background("#edf2f7").Padding(4).AlignRight().Text("Saldo Vigente").Bold();
                                            });

                                            decimal totalInicial = 0m;
                                            decimal totalPago = 0m;
                                            decimal totalVigente = 0m;

                                            foreach (var p in listaPedidosFiltro)
                                            {
                                                decimal vigente = Math.Max(0m, p.ValorVigente);
                                                totalInicial += p.Valor;
                                                totalPago += p.ValorPago;
                                                totalVigente += vigente;

                                                string refStr = p.CRR.HasValue ? p.CRR.Value.ToString("0") : $"#{p.Id}";

                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(p.Entidade?.Nome ?? "N/D").Bold();
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(refStr);
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).Text(p.DataPrimeiroVencimento.ToString("dd/MM/yyyy"));
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).AlignRight().Text($"MT {p.Valor.ToString("N2", culturaPt)}");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).AlignRight().Text($"MT {p.ValorPago.ToString("N2", culturaPt)}");
                                                table.Cell().BorderBottom(0.5f).BorderColor("#e2e8f0").Padding(4).AlignRight().Text($"MT {vigente.ToString("N2", culturaPt)}").Bold();
                                            }

                                            table.Cell().ColumnSpan(3).Background("#f1f5f9").Padding(4).Text($"TOTAL ({listaPedidosFiltro.Count} dívidas)").Bold();
                                            table.Cell().Background("#f1f5f9").Padding(4).AlignRight().Text($"MT {totalInicial.ToString("N2", culturaPt)}").Bold();
                                            table.Cell().Background("#f1f5f9").Padding(4).AlignRight().Text($"MT {totalPago.ToString("N2", culturaPt)}").Bold();
                                            table.Cell().Background("#f1f5f9").Padding(4).AlignRight().Text($"MT {totalVigente.ToString("N2", culturaPt)}").Bold().FontColor("#079b62");
                                        }
                                    });
                                });
                            }));
                    });
                });
            });

            byte[] pdfBytes = document.GeneratePdf();
            return File(pdfBytes, "application/pdf", $"Relatorio_Dividas_{tipoRelatorio}_{DateTime.Now:yyyyMMdd}.pdf");
        }
    }
}