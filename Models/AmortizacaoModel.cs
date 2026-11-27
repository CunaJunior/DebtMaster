using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Analise.Models
{
    [Table("Amortizacoes")]
    public class AmortizacaoModel
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int PedidoId { get; set; }

        [ForeignKey("PedidoId")]
        public virtual PedidoModel Pedido { get; set; }

        public long? CRR { get; set; }

        [Required]
        public int NR { get; set; }

        [Required]
        [DataType(DataType.Date)]
        public DateTime Vencimento { get; set; }

        // Componentes da Prestação
        [Column(TypeName = "decimal(18,2)")]
        public decimal Prestacao { get; set; } = 0;

        // Histórico de Valores Pagos
        [Column(TypeName = "decimal(18,2)")]
        public decimal PrestacaoPago { get; set; } = 0;

        [Column(TypeName = "decimal(18,2)")]
        public decimal Capital { get; set; } = 0;

        // Histórico de Valores Pagos
        [Column(TypeName = "decimal(18,2)")]
        public decimal Juro { get; set; } = 0;

        // --- PROPRIEDADES CALCULADAS DIGNAS DE LÓGICA DE NEGÓCIO ---

        // 1. Dias de atraso (calculado dinamicamente caso a data atual ultrapasse o vencimento)
        [NotMapped]
        public int DiasAtraso => DateTime.Today > Vencimento ? (DateTime.Today - Vencimento).Days : 0;

        // 2. Total acumulado por pagar
        [NotMapped]
        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalPorPagar => Prestacao - PrestacaoPago;
        public DateTime? DataPagamento { get; set; }
    }
}