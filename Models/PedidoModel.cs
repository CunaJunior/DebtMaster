using Analise.Enuns;
using Microsoft.AspNetCore.Mvc.Rendering;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Analise.Models
{
    public enum TipoPrestacaoDividaEnum
    {
        [Display(Name = "Parcela Única")]
        ParcelaUnica = 1,

        [Display(Name = "Prestações Fixas")]
        PrestacoesFixas = 2,

        [Display(Name = "Juro Mensal sobre Capital Remanescente")]
        JuroMensalSaldoDevedor = 3
    }

    public class PedidoModel
    {
        [Key]
        public int Id { get; set; }

        [Column(TypeName = "bigint")]
        public long? CRR { get; set; }

        public DateTimeOffset? DataPagamento { get; set; }

        [Required(ErrorMessage = "Informe a entidade / credor associado.")]
        public int EntidadeId { get; set; }

        [ForeignKey("EntidadeId")]
        public virtual EntidadeModel Entidade { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        [Required(ErrorMessage = "O valor da dívida é obrigatório.")]
        public decimal Valor { get; set; }

        [Required(ErrorMessage = "O prazo é obrigatório.")]
        public int Prazo { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        [Required(ErrorMessage = "A taxa de juro é obrigatória.")]
        public decimal Taxa { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Prestacao { get; set; }

        [Required(ErrorMessage = "Selecione o tipo de prestação.")]
        public TipoPrestacaoDividaEnum TipoPrestacao { get; set; } = TipoPrestacaoDividaEnum.PrestacoesFixas;

        [DataType(DataType.Date)]
        public DateTime DataPrimeiroVencimento { get; set; } = DateTime.Today.AddMonths(1);

        [StringLength(320, ErrorMessage = "O campo destino deve ter no máximo 320 caracteres.")]
        public string Destino { get; set; }

        // 3 = Vigente (conforme seu fluxo de desembolso/vigência)
        public int EstadoId { get; set; } = 3;

        public DateTime DataCadastro { get; set; } = DateTime.Now;

        public int? UsuarioId { get; set; }

        [ForeignKey("UsuarioId")]
        public virtual UsuarioModel Usuario { get; set; }

        public decimal ValorPago { get; set; } = 0;

        [NotMapped]
        public decimal ValorVigente => Valor - ValorPago;

        public DateTimeOffset? DataDesembolso { get; set; }

        // --- AUXILIARES PARA VIEW E POST DO PLANO ---
        [NotMapped]
        public List<SelectListItem> ListaEntidades { get; set; } = new();

        [NotMapped]
        public List<SelectListItem> ListaUsuarios { get; set; } = new();

        [NotMapped]
        public List<AmortizacaoModel> PlanoAmortizacao { get; set; } = new();
    }
}