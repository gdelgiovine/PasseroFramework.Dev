using System;
using System.Data;

namespace Passero.Framework
{
    public class TransactionScope : IDisposable
    {
        public IDbTransaction Transaction { get; } // Proprietà pubblica per accedere alla transazione
        private bool _committed;
        private bool _disposed;

        public TransactionScope(IDbConnection connection, IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
        {
            Transaction = (connection ?? throw new ArgumentNullException(nameof(connection)))
                .BeginTransaction(isolationLevel);
        }

        private void EnsureActive()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(TransactionScope));
            if (_committed)
                throw new InvalidOperationException("La transazione è già stata completata.");
        }

        public void Commit()
        {
            EnsureActive();
            Transaction.Commit();
            _committed = true;
        }

        public void Rollback()
        {
            EnsureActive();
            Transaction.Rollback();
            _committed = true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            try
            {
                if (!_committed)
                    Transaction.Rollback();
            }
            finally
            {
                Transaction.Dispose();
            }
        }
    }
}
