using Analise.Models;
using Microsoft.EntityFrameworkCore;

namespace Analise.Data
{
    public class BancoContext :DbContext
    {
        public BancoContext(DbContextOptions<BancoContext> options) : base(options)
        {

        }
        
        public DbSet<UsuarioModel> Usuarios { get; set; }
        public DbSet<EntidadeModel> Entidades { get; set; }
        public DbSet<PedidoModel> Pedidos { get; set; }
        public DbSet<MovimentoExternoModel> MovimentosExternos { get; set; }
        public DbSet<AmortizacaoModel> Amortizacoes { get; set; }


        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            //modelBuilder.ApplyConfiguration(new RegistoMap());
            base.OnModelCreating(modelBuilder);
        }
    }
}
