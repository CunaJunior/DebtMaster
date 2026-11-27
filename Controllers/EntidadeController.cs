using Analise.Filters;
using Analise.Helper;
using Analise.Models;
using Analise.Repositorio;
using Microsoft.AspNetCore.Mvc;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Analise.Controllers
{
    [PaginaParaUsuarioLogado]
    public class EntidadeController : Controller
    {
        private readonly IEntidadeRepositorio _entidadeRepositorio;
        private readonly ISessao _sessao;
        private readonly IWebHostEnvironment _webHostEnvironment;

        public EntidadeController(
            IEntidadeRepositorio entidadeRepositorio,
            ISessao sessao,
            IWebHostEnvironment webHostEnvironment)
        {
            _webHostEnvironment = webHostEnvironment;
            _entidadeRepositorio = entidadeRepositorio;
            _sessao = sessao;
        }

        public IActionResult Detalhes(int id)
        {
            var entidade = _entidadeRepositorio.ListarPorId(id);

            if (entidade == null)
            {
                TempData["MensagemErro"] = "Entidade não encontrada!";
                return RedirectToAction("Ver");
            }

            var viewModel = new EntidadeViewModel
            {
                EntidadeNome = entidade
            };

            return View(viewModel);
        }

        public IActionResult Ver()
        {
            var viewModel = new EntidadeViewModel
            {
                EntidadeNome = new EntidadeModel(),
                ListaEntidades = _entidadeRepositorio.BuscarTodos()
            };

            return View(viewModel);
        }

        [HttpGet]
        public IActionResult Criar()
        {
            var entidade = new EntidadeModel
            {
                Ativo = true,
                TipoCliente = "Individual"
            };

            return View(entidade);
        }

        [HttpGet]
        public IActionResult Editar(int id)
        {
            var entidade = _entidadeRepositorio.ListarPorId(id);

            if (entidade == null)
            {
                TempData["MensagemErro"] = "Entidade não encontrada!";
                return RedirectToAction("Ver");
            }

            return View(entidade);
        }

        // Endpoint AJAX para verificar duplicidade de NUIT
        [HttpGet]
        public IActionResult VerificarDuplicado(string nuit, int? idAtual)
        {
            if (string.IsNullOrWhiteSpace(nuit))
            {
                return Json(new { encontrado = false });
            }

            string nuitLimpo = nuit.Trim();

            var entidadeExistente = _entidadeRepositorio.BuscarTodos()
                .FirstOrDefault(e =>
                    (!idAtual.HasValue || e.Id != idAtual.Value) &&
                    !string.IsNullOrWhiteSpace(e.Nuit) &&
                    e.Nuit.Trim() == nuitLimpo
                );

            if (entidadeExistente != null)
            {
                return Json(new
                {
                    encontrado = true,
                    id = entidadeExistente.Id,
                    nome = entidadeExistente.Nome,
                    tipoCliente = entidadeExistente.TipoCliente,
                    nuit = entidadeExistente.Nuit,
                    telefone = entidadeExistente.Telefone
                });
            }

            return Json(new { encontrado = false });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Criar(EntidadeModel model)
        {
            int usuarioId = HttpContext.Session.GetInt32("UsuarioId") ?? 0;

            try
            {
                if (!ModelState.IsValid)
                {
                    model.UsuarioId = usuarioId > 0 ? usuarioId : null;
                    model.DataCadastro = DateTimeOffset.Now;

                    _entidadeRepositorio.Adicionar(model);

                    TempData["MensagemSucesso"] = "Registado com sucesso!";
                    return RedirectToAction("Ver");
                }

                return View(model);
            }
            catch (Exception erro)
            {
                TempData["MensagemErro"] = $"Erro ao registar: {erro.Message}";
                return View(model);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Editar(EntidadeModel model)
        {
            int usuarioId = HttpContext.Session.GetInt32("UsuarioId") ?? 0;

            try
            {
                if (ModelState.IsValid)
                {
                    var entidadeExistente = _entidadeRepositorio.ListarPorId(model.Id);

                    if (entidadeExistente == null)
                    {
                        TempData["MensagemErro"] = "Não encontrado!";
                        return RedirectToAction("Ver");
                    }

                    // Atualiza apenas os campos editáveis preservando DataCadastro
                    entidadeExistente.Nome = model.Nome;
                    entidadeExistente.Nuit = model.Nuit;
                    entidadeExistente.TipoCliente = model.TipoCliente;
                    entidadeExistente.Telefone = model.Telefone;
                    entidadeExistente.Alternativo = model.Alternativo;
                    entidadeExistente.Email = model.Email;
                    entidadeExistente.Endereco = model.Endereco;
                    entidadeExistente.Ativo = model.Ativo;
                    entidadeExistente.UsuarioId = usuarioId > 0 ? usuarioId : entidadeExistente.UsuarioId;

                    await Task.Run(() => _entidadeRepositorio.Actualizar(entidadeExistente));

                    TempData["MensagemSucesso"] = "Actualizado com sucesso!";
                    return RedirectToAction("Ver");
                }

                return View("Editar", model);
            }
            catch (Exception erro)
            {
                TempData["MensagemErro"] = $"Ops, erro ao actualizar dados! Detalhes: {erro.Message}";
                return RedirectToAction("Editar", new { id = model.Id });
            }
        }

        [HttpGet]
        public IActionResult GerarFichaClientePdf(int id)
        {
            var usuarioLogado = _sessao.BuscarSessaoDoUsuario();
            if (usuarioLogado == null) return RedirectToAction("Index", "Login");

            var entidade = _entidadeRepositorio.ListarPorId(id);
            if (entidade == null) return NotFound();

            bool isEmpresa = entidade.TipoCliente == "Empresarial";
            string tipoClienteStr = isEmpresa ? "Empresarial" : "Particular";
            string numeroProcesso = $"CLI-{DateTime.Now:yyyyMMdd}-{entidade.Id}";
            string tituloFicha = isEmpresa ? "FICHA DE CLIENTE EMPRESARIAL" : "FICHA DE CLIENTE PARTICULAR";

            byte[]? logoBytes = System.IO.File.Exists(Path.Combine(_webHostEnvironment.WebRootPath, "images", "logo.png"))
                ? System.IO.File.ReadAllBytes(Path.Combine(_webHostEnvironment.WebRootPath, "images", "logo.png")) : null;

            byte[]? marcaDaguaBytes = System.IO.File.Exists(Path.Combine(_webHostEnvironment.WebRootPath, "images", "MarcaAgua.png"))
                ? System.IO.File.ReadAllBytes(Path.Combine(_webHostEnvironment.WebRootPath, "images", "MarcaAgua.png")) : null;

            var documentoPdf = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.MarginTop(36);
                    page.MarginBottom(75);
                    page.MarginLeft(36);
                    page.MarginRight(36);
                    page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(9.5f).FontColor("#172b4d"));

                    page.Footer().AlignCenter().Column(col =>
                    {
                        col.Item().LineHorizontal(1f).LineColor("#b89735");
                        col.Item().PaddingTop(4).Text(PadraoTimbradoComponent.RodapeTimbrado).FontSize(10.5f).FontColor("#079b62").Bold();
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
                            tituloFicha,
                            numeroProcesso,
                            logoBytes,
                            marcaDaguaBytes,
                            conteudo =>
                            {
                                conteudo.Column(col =>
                                {
                                    col.Spacing(8);

                                    // 1. IDENTIFICAÇÃO & DOCUMENTAÇÃO
                                    col.Item().Background("#f5f7fb").Padding(5).Text("1. IDENTIFICAÇÃO & DOCUMENTAÇÃO").Bold().FontSize(9.5f).FontColor("#172b4d");

                                    col.Item().PaddingTop(3).Column(inner =>
                                    {
                                        inner.Item().Row(row =>
                                        {
                                            row.RelativeItem(8).Text(t =>
                                            {
                                                t.Span(isEmpresa ? "Razão Social: " : "Nome Completo: ").Bold();
                                                t.Span(entidade.Nome ?? "N/A");
                                            });
                                            row.RelativeItem(4).Text(t =>
                                            {
                                                t.Span("Tipo: ").Bold();
                                                t.Span(tipoClienteStr);
                                            });
                                        });
                                        inner.Item().PaddingTop(3).Row(row =>
                                        {
                                            row.RelativeItem(6).Text(t =>
                                            {
                                                t.Span("NUIT: ").Bold();
                                                t.Span(string.IsNullOrWhiteSpace(entidade.Nuit) ? "-" : entidade.Nuit);
                                            });
                                            row.RelativeItem(6).Text(t =>
                                            {
                                                t.Span("Estado: ").Bold();
                                                t.Span(entidade.Ativo ? "Ativo" : "Inativo");
                                            });
                                        });
                                    });

                                    // 4. LOCALIZAÇÃO E CONTACTOS
                                    col.Item().Background("#f5f7fb").Padding(5).Text("4. LOCALIZAÇÃO E CONTACTOS").Bold().FontSize(9.5f).FontColor("#172b4d");

                                    col.Item().PaddingTop(3).Column(inner =>
                                    {
                                        inner.Item().Text(t =>
                                        {
                                            t.Span("Endereço Completo: ").Bold();
                                            t.Span(string.IsNullOrWhiteSpace(entidade.Endereco) ? "-" : entidade.Endereco);
                                        });
                                        inner.Item().PaddingTop(3).Row(row =>
                                        {
                                            row.RelativeItem(4).Text(t =>
                                            {
                                                t.Span("Principal: ").Bold();
                                                t.Span(string.IsNullOrWhiteSpace(entidade.Telefone) ? "-" : entidade.Telefone);
                                            });
                                            row.RelativeItem(4).Text(t =>
                                            {
                                                t.Span("Alternativo: ").Bold();
                                                t.Span(string.IsNullOrWhiteSpace(entidade.Alternativo) ? "-" : entidade.Alternativo);
                                            });
                                            row.RelativeItem(4).Text(t =>
                                            {
                                                t.Span("Email: ").Bold();
                                                t.Span(string.IsNullOrWhiteSpace(entidade.Email) ? "-" : entidade.Email);
                                            });
                                        });
                                    });

                                    // LOCAL E DATA CENTRALIZADOS
                                    var culturaPt = new System.Globalization.CultureInfo("pt-PT");
                                    col.Item().PaddingTop(15).AlignCenter()
                                        .Text($"Maputo, aos {DateTime.Now.ToString("dd 'de' MMMM 'de' yyyy", culturaPt)}")
                                        .FontSize(8.5f).Italic();

                                    col.Item().PaddingTop(12);

                                    // ASSINATURAS
                                    col.Item().Table(table =>
                                    {
                                        table.ColumnsDefinition(columns =>
                                        {
                                            columns.RelativeColumn();
                                            columns.ConstantColumn(40);
                                            columns.RelativeColumn();
                                        });

                                        table.Cell().Column(c =>
                                        {
                                            c.Item().PaddingBottom(4).LineHorizontal(0.5f).LineColor("#718096");
                                            c.Item().Text("Assinatura do Cliente / Representante").FontSize(8.5f).Bold();
                                            c.Item().PaddingTop(2).Text(entidade.Nome ?? "N/A").FontSize(8f).FontColor("#4a5568");
                                        });

                                        table.Cell();

                                        table.Cell().Column(c =>
                                        {
                                            c.Item().PaddingBottom(4).LineHorizontal(0.5f).LineColor("#718096");
                                            c.Item().Text("Pelo Atendimento / Operator").FontSize(8.5f).Bold();
                                            c.Item().PaddingTop(2).Text(PadraoTimbradoComponent.NomeEmpresa).FontSize(8f).FontColor("#4a5568");
                                        });
                                    });
                                });
                            }));
                    });
                });
            });

            byte[] bytes = documentoPdf.GeneratePdf();
            return File(bytes, "application/pdf", $"Ficha_Cliente_{entidade.Id}.pdf");
        }
    }
}