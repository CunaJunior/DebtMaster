using Analise.Data;
using Analise.Models;
using Microsoft.EntityFrameworkCore;

namespace Analise.Repositorio
{
    public class EntidadeRepositorio : IEntidadeRepositorio
    {
        private readonly BancoContext _context;

        public EntidadeRepositorio(BancoContext bancoContext)
        {
            _context = bancoContext;
        }

        public EntidadeModel? ListarPorId(int id)
        {
            return _context.Entidades
                .AsNoTracking()
                .FirstOrDefault(x => x.Id == id);
        }

        public List<EntidadeModel> BuscarTodos()
        {
            return _context.Entidades
                .AsNoTracking()
                .OrderByDescending(x => x.Id)
                .ToList();
        }

        public EntidadeModel Adicionar(EntidadeModel entidade)
        {
            entidade.DataCadastro = DateTimeOffset.Now;

            _context.Entidades.Add(entidade);
            _context.SaveChanges();

            return entidade;
        }

        public EntidadeModel Actualizar(EntidadeModel entidade)
        {
            EntidadeModel? entidadeDB = _context.Entidades.FirstOrDefault(x => x.Id == entidade.Id);

            if (entidadeDB == null)
                throw new Exception("Entidade não encontrada para actualização!");

            entidadeDB.Nome = entidade.Nome;
            entidadeDB.Nuit = entidade.Nuit;
            entidadeDB.TipoCliente = entidade.TipoCliente;
            entidadeDB.Telefone = entidade.Telefone;
            entidadeDB.Alternativo = entidade.Alternativo;
            entidadeDB.Email = entidade.Email;
            entidadeDB.Endereco = entidade.Endereco;
            entidadeDB.Ativo = entidade.Ativo;

            if (entidade.UsuarioId.HasValue && entidade.UsuarioId.Value > 0)
                entidadeDB.UsuarioId = entidade.UsuarioId;

            if (entidade.AgenciaId.HasValue)
                entidadeDB.AgenciaId = entidade.AgenciaId;

            _context.SaveChanges();

            return entidadeDB;
        }
    }
}