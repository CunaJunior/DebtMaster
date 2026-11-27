using Analise.Data;
using Analise.Enuns;
using Analise.Filters;
using Analise.Helper;
using Analise.Models;
using Analise.Repositorio;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Analise.Controllers
{
    public class AmortizacaoPagamentoInput
    {
        public int Id { get; set; }
    }

    [PaginaParaUsuarioLogado]
    public class PedidoController : Controller
    {
        private readonly IPedidoRepositorio _pedidoRepositorio;
        private readonly IEntidadeRepositorio _entidadeRepositorio;
        private readonly IUsuarioRepositorio _usuarioRepositorio;
        private readonly ISessao _sessao;
        private readonly BancoContext _bancoContext;
        private readonly IWebHostEnvironment _webHostEnvironment;

        public PedidoController(
            IPedidoRepositorio pedidoRepositorio,
            IEntidadeRepositorio entidadeRepositorio,
            IUsuarioRepositorio usuarioRepositorio,
            ISessao sessao,
            BancoContext bancoContext,
            IWebHostEnvironment webHostEnvironment)
        {
            _pedidoRepositorio = pedidoRepositorio;
            _entidadeRepositorio = entidadeRepositorio;
            _usuarioRepositorio = usuarioRepositorio;
            _sessao = sessao;
            _bancoContext = bancoContext;
            _webHostEnvironment = webHostEnvironment;
        }

        public async Task<IActionResult> Ver()
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");

            var pedidos = await _pedidoRepositorio.BuscarTodosAsync();
            var viewModel = new PedidoViewModel { ListaPedidos = pedidos };
            return View(viewModel);
        }

        [HttpGet]
        public async Task<IActionResult> Criar()
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");

            var entidades = _entidadeRepositorio.BuscarTodos();
            var usuarios = _usuarioRepositorio.BuscarTodos()
                .OrderBy(u => u.Id)
                .Skip(1)
                .ToList();

            var pedidoModel = new PedidoModel
            {
                TipoPrestacao = TipoPrestacaoDividaEnum.PrestacoesFixas,
                DataPrimeiroVencimento = DateTime.Today.AddMonths(1),
                Prazo = 1,
                Taxa = 0,
                ListaEntidades = entidades.Select(e => new SelectListItem { Text = e.Nome, Value = e.Id.ToString() }).ToList(),
                ListaUsuarios = usuarios.Select(u => new SelectListItem { Text = u.Nome, Value = u.Id.ToString() }).ToList(),
                UsuarioId = usuarioLogado.Id
            };

            return View(pedidoModel);
        }

        private async Task<long> GerarProximoCrrAsync(int entidadeId)
        {
            int historicoCount = await _bancoContext.Pedidos
                .AsNoTracking()
                .CountAsync(p => p.EntidadeId == entidadeId);

            int proximoSequencial = historicoCount + 1;
            string crrFormatado = $"{entidadeId}00{proximoSequencial}";

            return long.TryParse(crrFormatado, out long crrNumero)
                ? crrNumero
                : (entidadeId * 1000L) + proximoSequencial;
        }

        [HttpGet]
        public async Task<IActionResult> ObterProximoCrr(int entidadeId)
        {
            if (entidadeId <= 0)
                return Json(new { crr = "" });

            long proximoCrr = await GerarProximoCrrAsync(entidadeId);
            return Json(new { crr = proximoCrr });
        }
        [HttpPost]
        [PermissaoPerfil(PerfilEnum.Admin, PerfilEnum.Super, PerfilEnum.Gerente)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Criar(PedidoModel pedido)
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");

            ModelState.Remove("CRR");
            ModelState.Remove("Prestacao");
            ModelState.Remove("EstadoId");
            ModelState.Remove("DataCadastro");
            ModelState.Remove("Entidade");
            ModelState.Remove("Usuario");
            ModelState.Remove("ListaEntidades");
            ModelState.Remove("ListaUsuarios");

            foreach (var key in ModelState.Keys
                .Where(k => k.StartsWith("PlanoAmortizacao") &&
                            (k.EndsWith(".Pedido") || k.EndsWith(".Entidade") || k.EndsWith(".CRR")))
                .ToList())
            {
                ModelState.Remove(key);
            }

            if (pedido.EntidadeId <= 0)
                ModelState.AddModelError(nameof(pedido.EntidadeId), "Selecione um credor / entidade.");

            if (pedido.Valor <= 0)
                ModelState.AddModelError(nameof(pedido.Valor), "Informe um valor maior que zero.");

            if (pedido.Prazo <= 0)
                ModelState.AddModelError(nameof(pedido.Prazo), "Informe um prazo maior que zero.");

            if (ModelState.IsValid)
            {
                using var transaction = await _bancoContext.Database.BeginTransactionAsync();
                try
                {
                    var agora = DateTimeOffset.Now;

                    // 1. Submeter a dívida já vigente (EstadoId = 3)
                    pedido.UsuarioId = usuarioLogado.Id;
                    pedido.EstadoId = 3;
                    pedido.DataCadastro = DateTime.Now;
                    pedido.DataDesembolso = agora;
                    pedido.ValorPago = 0;
                    pedido.CRR = await GerarProximoCrrAsync(pedido.EntidadeId); ;

                    var linhasPlano = (pedido.PlanoAmortizacao != null && pedido.PlanoAmortizacao.Any())
                        ? pedido.PlanoAmortizacao
                        : GerarLinhasPlanoAmortizacao(pedido);

                    pedido.Prestacao = linhasPlano.FirstOrDefault()?.Prestacao ?? pedido.Valor;

                    await _pedidoRepositorio.AdicionarAsync(pedido);

                    // 2. Gravar o plano de amortização com as datas (incluindo ajustes manuais)
                    int nr = 1;
                    foreach (var item in linhasPlano)
                    {
                        var amortizacao = new AmortizacaoModel
                        {
                            PedidoId = pedido.Id,
                            CRR = pedido.CRR,
                            NR = item.NR > 0 ? item.NR : nr,
                            Vencimento = item.Vencimento == default
                                ? pedido.DataPrimeiroVencimento.AddMonths(nr - 1)
                                : item.Vencimento,
                            Prestacao = Math.Round(item.Prestacao, 2),
                            Capital = Math.Round(item.Capital, 2),
                            Juro = Math.Round(item.Juro, 2),
                            PrestacaoPago = 0
                        };

                        await _bancoContext.Amortizacoes.AddAsync(amortizacao);
                        nr++;
                    }

                    // 3. Lançar no extrato externo a operação de débito para o credor
                    var entidade = await _bancoContext.Entidades.FirstOrDefaultAsync(e => e.Id == pedido.EntidadeId);
                    string nomeCredor = entidade?.Nome ?? "Credor";

                    var movimentoExterno = new MovimentoExternoModel
                    {
                        Descricao = string.IsNullOrWhiteSpace(pedido.Destino)
                            ? $"Registo de dívida - {nomeCredor}"
                            : $"{pedido.Destino} - {nomeCredor}",
                        Debito = pedido.Valor,
                        Credito = 0,
                        Crr = pedido.CRR,
                        EntidadeId = pedido.EntidadeId,
                        TipoOperacao = "Débito Credor",
                        DataCadastro = agora,
                        UsuarioId = usuarioLogado.Id
                    };

                    await _bancoContext.MovimentosExternos.AddAsync(movimentoExterno);
                    await _bancoContext.SaveChangesAsync();
                    await transaction.CommitAsync();

                    TempData["MensagemSucesso"] = "Dívida registada como vigente, plano salvo e extrato externo atualizado!";
                    return RedirectToAction(nameof(Ver));
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync();
                    var detalhesEx = ex.InnerException != null
                        ? $"{ex.Message} | Inner: {ex.InnerException.Message}"
                        : ex.Message;

                    TempData["MensagemErro"] = "Erro ao registar dívida: " + detalhesEx;
                }
            }
            else
            {
                var errosDetalhados = ModelState
                    .Where(kvp => kvp.Value != null && kvp.Value.Errors.Any())
                    .Select(kvp =>
                    {
                        var campo = string.IsNullOrWhiteSpace(kvp.Key) ? "Geral" : kvp.Key;
                        var msgs = string.Join(", ", kvp.Value!.Errors.Select(e =>
                            !string.IsNullOrWhiteSpace(e.ErrorMessage)
                                ? e.ErrorMessage
                                : (e.Exception?.Message ?? "Valor inválido")));
                        return $"[{campo}]: {msgs}";
                    })
                    .ToList();

                TempData["MensagemErro"] = errosDetalhados.Any()
                    ? "Verifique os campos preenchidos: " + string.Join(" | ", errosDetalhados)
                    : "Por favor, verifique os campos preenchidos.";
            }

            var entidades = _entidadeRepositorio.BuscarTodos();
            var usuarios = _usuarioRepositorio.BuscarTodos().OrderBy(u => u.Id).Skip(1).ToList();
            pedido.ListaEntidades = entidades.Select(e => new SelectListItem { Text = e.Nome, Value = e.Id.ToString() }).ToList();
            pedido.ListaUsuarios = usuarios.Select(u => new SelectListItem { Text = u.Nome, Value = u.Id.ToString() }).ToList();

            return View(pedido);
        }

        [HttpGet]
        public async Task<IActionResult> Pagamento(int? id)
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");
            if (id == null) return NotFound();

            var pedido = await _pedidoRepositorio.BuscarPorIdAsync(id.Value);
            if (pedido == null) return NotFound();

            ViewBag.ListaAmortizacoes = pedido.PlanoAmortizacao ?? new List<AmortizacaoModel>();
            return View(pedido);
        }

        [HttpPost]
        [PermissaoPerfil(PerfilEnum.Admin, PerfilEnum.Super, PerfilEnum.Gerente)]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ProcessarPagamento(
     int pedidoId,
     decimal valorDeposito,
     List<AmortizacaoPagamentoInput>? amortizacoes)
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");

            if (valorDeposito <= 0)
            {
                TempData["MensagemErro"] = "Informe um valor de pagamento válido maior que zero.";
                return RedirectToAction(nameof(Pagamento), new { id = pedidoId });
            }

            var pedido = await _bancoContext.Pedidos
                .Include(p => p.Entidade)
                .FirstOrDefaultAsync(p => p.Id == pedidoId);

            if (pedido == null)
            {
                TempData["MensagemErro"] = "Registo de dívida não encontrado.";
                return RedirectToAction(nameof(Ver));
            }

            using var transaction = await _bancoContext.Database.BeginTransactionAsync();
            try
            {
                var agora = DateTimeOffset.Now;
                var itensPlano = await _bancoContext.Amortizacoes
                    .Where(a => a.PedidoId == pedido.Id)
                    .OrderBy(a => a.NR)
                    .ToListAsync();

                decimal saldoDisponivel = Math.Round(valorDeposito, 2);
                decimal totalAlocadoGeral = 0m;

                // Percorre sempre da prestação mais antiga (menor NR) para a seguinte
                foreach (var item in itensPlano)
                {
                    if (saldoDisponivel <= 0m) break;

                    decimal prestacaoTotal = Math.Round(item.Capital + item.Juro, 2);
                    decimal jaPagoNaPrestacao = Math.Round(Math.Min(prestacaoTotal, Math.Max(0m, item.PrestacaoPago)), 2);

                    // Imputação dentro da prestação atual: 1.º Juro, 2.º Capital
                    decimal juroJaPago = Math.Min(jaPagoNaPrestacao, Math.Max(0m, item.Juro));
                    decimal juroEmFalta = Math.Round(Math.Max(0m, item.Juro - juroJaPago), 2);

                    decimal capitalJaPago = Math.Max(0m, jaPagoNaPrestacao - juroJaPago);
                    decimal capitalEmFalta = Math.Round(Math.Max(0m, item.Capital - capitalJaPago), 2);

                    if (juroEmFalta <= 0m && capitalEmFalta <= 0m)
                        continue; // Prestação já quitada, segue para a próxima

                    decimal abaterJuro = Math.Round(Math.Min(saldoDisponivel, juroEmFalta), 2);
                    saldoDisponivel = Math.Round(saldoDisponivel - abaterJuro, 2);

                    decimal abaterCapital = Math.Round(Math.Min(saldoDisponivel, capitalEmFalta), 2);
                    saldoDisponivel = Math.Round(saldoDisponivel - abaterCapital, 2);

                    decimal pagoNestaPrestacao = Math.Round(abaterJuro + abaterCapital, 2);
                    if (pagoNestaPrestacao > 0m)
                    {
                        item.Prestacao = prestacaoTotal;
                        item.PrestacaoPago = Math.Round(jaPagoNaPrestacao + pagoNestaPrestacao, 2);
                        item.DataPagamento = DateTime.Now;
                        totalAlocadoGeral = Math.Round(totalAlocadoGeral + pagoNestaPrestacao, 2);
                        _bancoContext.Amortizacoes.Update(item);
                    }

                    // Se ainda sobrar saldoDisponivel, o loop passa naturalmente para a próxima prestação
                }

                if (totalAlocadoGeral <= 0m)
                {
                    throw new Exception("Não foi possível alocar o valor informado às prestações em aberto.");
                }

                pedido.ValorPago = Math.Round(pedido.ValorPago + totalAlocadoGeral, 2);
                pedido.DataPagamento = agora;

                // Se for Juro Mensal sobre Capital Remanescente e ainda houver saldo devedor,
                // atualiza o juro da próxima prestação em aberto sobre o capital remanescente
                if (pedido.TipoPrestacao == TipoPrestacaoDividaEnum.JuroMensalSaldoDevedor && pedido.ValorVigente > 0m)
                {
                    var proximaLinha = itensPlano
                        .OrderBy(a => a.NR)
                        .FirstOrDefault(a => (a.Prestacao - a.PrestacaoPago) > 0m);

                    if (proximaLinha != null)
                    {
                        decimal novoJuro = Math.Round(pedido.ValorVigente * (pedido.Taxa / 100m), 2);
                        proximaLinha.Capital = Math.Round(pedido.ValorVigente, 2);
                        proximaLinha.Juro = novoJuro;
                        proximaLinha.Prestacao = Math.Round(proximaLinha.Capital + novoJuro, 2);
                        _bancoContext.Amortizacoes.Update(proximaLinha);
                    }
                }

                decimal totalPrestacoesEmDivida = itensPlano.Sum(a => Math.Max(0m, a.TotalPorPagar));
                if (totalPrestacoesEmDivida <= 0m)
                {
                    pedido.EstadoId = 5; // Liquidado
                }

                await _pedidoRepositorio.AtualizarAsync(pedido);

                string nomeCredor = pedido.Entidade?.Nome ?? "Credor";
                var movimentoExterno = new MovimentoExternoModel
                {
                    Descricao = $"Reembolso / Pagamento - {nomeCredor}",
                    Credito = totalAlocadoGeral,
                    Debito = 0,
                    Crr = pedido.CRR,
                    EntidadeId = pedido.EntidadeId,
                    TipoOperacao = "Reembolso Dívida",
                    DataCadastro = agora,
                    UsuarioId = usuarioLogado.Id
                };

                await _bancoContext.MovimentosExternos.AddAsync(movimentoExterno);
                await _bancoContext.SaveChangesAsync();
                await transaction.CommitAsync();

                TempData["MensagemSucesso"] = $"Pagamento de MT {totalAlocadoGeral:N2} registado com sucesso! Valor em falta (prestações): MT {totalPrestacoesEmDivida:N2}.";
                return RedirectToAction(nameof(Pagamento), new { id = pedido.Id });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                TempData["MensagemErro"] = "Erro ao processar pagamento: " + (ex.InnerException?.Message ?? ex.Message);
                return RedirectToAction(nameof(Pagamento), new { id = pedidoId });
            }
        }

        public async Task<IActionResult> Detalhes(int? id)
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");
            if (id == null) return NotFound();

            var pedido = await _pedidoRepositorio.BuscarPorIdAsync(id.Value);
            if (pedido == null) return NotFound();

            return View(pedido);
        }

        [HttpGet]
        public async Task<IActionResult> GerarReciboPagamentoPdf(int pedidoId, int? movimentoId, decimal? valorPago)
        {
            try
            {
                var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
                if (usuarioLogado == null) return RedirectToAction("Index", "Login");

                var pedido = await _pedidoRepositorio.BuscarPorIdAsync(pedidoId);
                if (pedido == null) return NotFound();

                var cli = pedido.Entidade;
                decimal valorRealPago = 0;

                if (movimentoId.HasValue && movimentoId.Value > 0)
                {
                    var movimento = await _bancoContext.MovimentosExternos
                        .FirstOrDefaultAsync(m => m.Id == movimentoId.Value);

                    if (movimento != null)
                        valorRealPago = movimento.Credito > 0 ? movimento.Credito : movimento.Debito;
                }
                else if (valorPago.HasValue && valorPago.Value > 0)
                {
                    valorRealPago = valorPago.Value;
                }
                else
                {
                    var ultimoMovimento = await _bancoContext.MovimentosExternos
                        .Where(m => m.EntidadeId == pedido.EntidadeId && m.TipoOperacao != null && m.TipoOperacao.Contains("Reembolso"))
                        .OrderByDescending(m => m.Id)
                        .FirstOrDefaultAsync();

                    if (ultimoMovimento != null)
                        valorRealPago = ultimoMovimento.Credito > 0 ? ultimoMovimento.Credito : ultimoMovimento.Debito;
                }

                var amortizacoes = await _bancoContext.Amortizacoes
                    .Where(a => a.PedidoId == pedidoId)
                    .OrderBy(a => a.NR)
                    .ToListAsync();

                // Cálculo da dívida pendente por componente: Juro em falta, Capital em falta e Soma
                decimal capitalEmFalta = 0m;
                decimal juroEmFalta = 0m;

                foreach (var item in amortizacoes)
                {
                    decimal prestacaoTotal = Math.Round(item.Capital + item.Juro, 2);
                    decimal jaPago = Math.Round(Math.Min(prestacaoTotal, Math.Max(0m, item.PrestacaoPago)), 2);

                    decimal juroPago = Math.Min(jaPago, Math.Max(0m, item.Juro));
                    decimal capitalPago = Math.Max(0m, jaPago - juroPago);

                    juroEmFalta += Math.Round(Math.Max(0m, item.Juro - juroPago), 2);
                    capitalEmFalta += Math.Round(Math.Max(0m, item.Capital - capitalPago), 2);
                }

                decimal totalEmFalta = Math.Round(capitalEmFalta + juroEmFalta, 2);

                string proximaVencimentoStr = "N/A";
                var proximaPrestacao = amortizacoes.FirstOrDefault(a => a.TotalPorPagar > 0);
                if (proximaPrestacao != null)
                    proximaVencimentoStr = proximaPrestacao.Vencimento.ToString("dd/MM/yyyy");

                string numeroProcesso = pedido.CRR.HasValue ? $"CRR-{pedido.CRR.Value:0}" : $"DIV-{pedido.Id}";
                string nomeCliente = cli?.Nome ?? "N/A";
                string nuitCliente = cli?.Nuit ?? "N/A";
                string contactoCliente = cli?.Telefone ?? "N/A";
                string operadorStr = usuarioLogado?.Login ?? "Administrador";

                byte[]? logoBytes = null;
                string caminhoLogo = Path.Combine(_webHostEnvironment.WebRootPath, "images", "logo.png");
                if (System.IO.File.Exists(caminhoLogo))
                    logoBytes = System.IO.File.ReadAllBytes(caminhoLogo);

                byte[]? marcaDaguaBytes = null;
                string caminhoMarcaDagua = Path.Combine(_webHostEnvironment.WebRootPath, "images", "MarcaAgua.png");
                if (System.IO.File.Exists(caminhoMarcaDagua))
                    marcaDaguaBytes = System.IO.File.ReadAllBytes(caminhoMarcaDagua);

                var pdfDocument = Document.Create(container =>
                {
                    container.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.MarginTop(36);
                        page.MarginBottom(75);
                        page.MarginLeft(36);
                        page.MarginRight(36);
                        page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(8.5f).FontColor("#172b4d"));

                        page.Footer().AlignCenter().Column(colRodape =>
                        {
                            colRodape.Item().LineHorizontal(1f).LineColor("#b89735");
                            colRodape.Item().PaddingTop(4).Text(PadraoTimbradoComponent.RodapeTimbrado).FontSize(10.5f).FontColor("#079b62").Bold();
                        });

                        page.Content().Layers(layers =>
                        {
                            if (marcaDaguaBytes != null)
                            {
                                layers.Layer().AlignCenter().AlignMiddle().Column(c =>
                                {
                                    c.Item().Width(420).Image(marcaDaguaBytes);
                                });
                            }

                            layers.PrimaryLayer().Component(new PadraoTimbradoComponent(
                                "RECIBO DE PAGAMENTO",
                                numeroProcesso,
                                logoBytes,
                                marcaDaguaBytes,
                                conteudo =>
                                {
                                    conteudo.Column(col =>
                                    {
                                        col.Spacing(8);

                                        void RenderizarViaRecibo(string viaTitulo)
                                        {
                                            col.Item().Column(reciboCol =>
                                            {
                                                reciboCol.Spacing(4);
                                                reciboCol.Item().Text($"Via: {viaTitulo}").FontSize(7.5f).FontColor("#718096").Italic();
                                                reciboCol.Item().PaddingVertical(2).LineHorizontal(0.8f).LineColor("#079b62");

                                                reciboCol.Item().Background("#f5f7fb").Padding(3).Text("1. DADOS DO CREDOR / ENTIDADE").Bold().FontSize(8.5f).FontColor("#172b4d");
                                                reciboCol.Item().Column(inner =>
                                                {
                                                    inner.Item().Row(row =>
                                                    {
                                                        row.RelativeItem(7).Text(t => { t.Span("Nome: ").Bold(); t.Span(nomeCliente); });
                                                        row.RelativeItem(5).Text(t => { t.Span("Contacto: ").Bold(); t.Span(contactoCliente); });
                                                    });
                                                    inner.Item().Row(row =>
                                                    {
                                                        row.RelativeItem(12).Text(t => { t.Span("NUIT: ").Bold(); t.Span(nuitCliente); });
                                                    });
                                                });

                                                reciboCol.Item().Background("#f5f7fb").Padding(3).Text("2. DETALHES DO PAGAMENTO").Bold().FontSize(8.5f).FontColor("#172b4d");
                                                reciboCol.Item().Column(inner =>
                                                {
                                                    inner.Item().Row(row =>
                                                    {
                                                        row.RelativeItem(6).Text(t => { t.Span("Valor Pago: ").Bold(); t.Span($"{valorRealPago:N2} MT").Bold().FontColor("#079b62"); });
                                                        row.RelativeItem(6).Text(t => { t.Span("Operador: ").Bold(); t.Span(operadorStr); });
                                                    });
                                                    inner.Item().Row(row =>
                                                    {
                                                        row.RelativeItem(12).Text(t => { t.Span("Próximo Vencimento: ").Bold(); t.Span(proximaVencimentoStr).Bold(); });
                                                    });
                                                });

                                                reciboCol.Item().Background("#f5f7fb").Padding(3).Text("3. DÍVIDA PENDENTE").Bold().FontSize(8.5f).FontColor("#172b4d");
                                                reciboCol.Item().Column(inner =>
                                                {
                                                    inner.Item().Row(row =>
                                                    {
                                                        row.RelativeItem(4).Text(t => { t.Span("Capital: ").Bold(); t.Span($"{capitalEmFalta:N2} MT").Bold(); });
                                                        row.RelativeItem(4).Text(t => { t.Span("Juro: ").Bold(); t.Span($"{juroEmFalta:N2} MT").Bold(); });
                                                        row.RelativeItem(4).Text(t => { t.Span("Soma: ").Bold(); t.Span($"{totalEmFalta:N2} MT").Bold().FontColor("#c53030"); });
                                                    });
                                                });

                                                reciboCol.Item().Background("#f5f7fb").Padding(3).Text("4. OBSERVAÇÕES").Bold().FontSize(8.5f).FontColor("#172b4d");
                                                reciboCol.Item().Text("Quantia registada para amortização da dívida e encargos previstos.").FontSize(7.5f).Italic().FontColor("#4a5568");

                                                reciboCol.Item().PaddingTop(10);
                                                reciboCol.Item().Table(table =>
                                                {
                                                    table.ColumnsDefinition(columns =>
                                                    {
                                                        columns.RelativeColumn();
                                                        columns.ConstantColumn(30);
                                                        columns.RelativeColumn();
                                                    });

                                                    table.Cell().Column(c =>
                                                    {
                                                        c.Item().PaddingBottom(3).LineHorizontal(0.5f).LineColor("#718096");
                                                        c.Item().Text("Assinatura").FontSize(8).Bold();
                                                    });

                                                    table.Cell();

                                                    table.Cell().Column(c =>
                                                    {
                                                        c.Item().PaddingBottom(3).LineHorizontal(0.5f).LineColor("#718096");
                                                        c.Item().Text("Pelo Operador").FontSize(8).Bold();
                                                    });
                                                });
                                            });
                                        }

                                        RenderizarViaRecibo("ORIGINAL");
                                        col.Item().PaddingVertical(10).Row(r => r.RelativeItem().LineHorizontal(0.8f).LineColor("#cbd5e0"));
                                        RenderizarViaRecibo("CÓPIA");
                                    });
                                }));
                        });
                    });
                });

                byte[] bytes = pdfDocument.GeneratePdf();
                return File(bytes, "application/pdf", $"Recibo_Pagamento_{pedido.Id}_{DateTime.Now:yyyyMMddHHmmss}.pdf");
            }
            catch (Exception ex)
            {
                return Content($"[ERRO AO GERAR RECIBO PDF]: {ex.Message} | Inner: {ex.InnerException?.Message}");
            }
        }

        private List<AmortizacaoModel> GerarLinhasPlanoAmortizacao(PedidoModel pedido)
        {
            var lista = new List<AmortizacaoModel>();
            decimal valor = pedido.Valor;
            int prazo = Math.Max(1, pedido.Prazo);
            decimal taxaMensal = pedido.Taxa / 100m;
            DateTime dataBase = pedido.DataPrimeiroVencimento == default
                ? DateTime.Today.AddMonths(1)
                : pedido.DataPrimeiroVencimento;

            if (pedido.TipoPrestacao == TipoPrestacaoDividaEnum.ParcelaUnica)
            {
                decimal juroTotal = Math.Round(valor * taxaMensal * prazo, 2);
                decimal totalUnico = Math.Round(valor + juroTotal, 2);

                lista.Add(new AmortizacaoModel
                {
                    NR = 1,
                    Vencimento = dataBase.AddMonths(prazo - 1),
                    Capital = Math.Round(valor, 2),
                    Juro = juroTotal,
                    Prestacao = totalUnico,
                    PrestacaoPago = 0
                });
                return lista;
            }

            if (pedido.TipoPrestacao == TipoPrestacaoDividaEnum.PrestacoesFixas)
            {
                decimal prestacaoFixa = taxaMensal > 0
                    ? valor * (taxaMensal * (decimal)Math.Pow((double)(1 + taxaMensal), prazo)) /
                      ((decimal)Math.Pow((double)(1 + taxaMensal), prazo) - 1)
                    : valor / prazo;

                decimal saldo = valor;
                for (int i = 1; i <= prazo; i++)
                {
                    decimal juro = Math.Round(saldo * taxaMensal, 2);
                    decimal capital = i == prazo
                        ? Math.Round(saldo, 2)
                        : Math.Round(prestacaoFixa - juro, 2);

                    decimal prestacaoLinha = i == prazo
                        ? Math.Round(capital + juro, 2)
                        : Math.Round(prestacaoFixa, 2);

                    saldo = Math.Max(0, saldo - capital);

                    lista.Add(new AmortizacaoModel
                    {
                        NR = i,
                        Vencimento = dataBase.AddMonths(i - 1),
                        Capital = capital,
                        Juro = juro,
                        Prestacao = prestacaoLinha,
                        PrestacaoPago = 0
                    });
                }
                return lista;
            }

            decimal capitalRemanescente = valor;
            decimal amortizacaoBase = Math.Round(valor / prazo, 2);

            for (int i = 1; i <= prazo; i++)
            {
                decimal juroMes = Math.Round(capitalRemanescente * taxaMensal, 2);
                decimal capitalMes = i == prazo
                    ? Math.Round(capitalRemanescente, 2)
                    : amortizacaoBase;

                decimal totalMes = Math.Round(juroMes + capitalMes, 2);
                capitalRemanescente = Math.Max(0, capitalRemanescente - capitalMes);

                lista.Add(new AmortizacaoModel
                {
                    NR = i,
                    Vencimento = dataBase.AddMonths(i - 1),
                    Capital = capitalMes,
                    Juro = juroMes,
                    Prestacao = totalMes,
                    PrestacaoPago = 0
                });
            }

            return lista;
        }
    }
}