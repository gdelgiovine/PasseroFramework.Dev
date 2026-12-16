using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Passero.Framework
{
    public partial class Repository<ModelClass> where ModelClass : class
    {
        /// <summary>
        /// Batch operations own their transaction unless the caller provides one.
        /// For external SQL Server transactions a savepoint prevents partial batch
        /// effects without committing or rolling back the caller's other work.
        /// </summary>
        private sealed class BatchTransactionScope : IDisposable
        {
            private readonly IDbTransaction _transaction;
            private readonly bool _ownsTransaction;
            private readonly SqlTransaction _sqlExternal;
            private readonly string _savepoint;
            private bool _completed;

            public IDbTransaction Transaction => _transaction;
            public bool OwnsTransaction => _ownsTransaction;
            public bool UsesExternalTransaction => !_ownsTransaction;

            public BatchTransactionScope(IDbConnection connection, IDbTransaction externalTransaction)
            {
                if (connection == null)
                    throw new InvalidOperationException("Connessione al database non inizializzata.");

                if (externalTransaction == null)
                {
                    if (connection.State != ConnectionState.Open)
                        connection.Open();
                    _transaction = connection.BeginTransaction();
                    _ownsTransaction = true;
                }
                else
                {
                    if (externalTransaction.Connection == null ||
                        !ReferenceEquals(externalTransaction.Connection, connection))
                        throw new InvalidOperationException("La transazione non appartiene alla connessione del repository.");

                    _sqlExternal = externalTransaction as SqlTransaction;
                    if (_sqlExternal == null)
                        throw new NotSupportedException(
                            "I batch atomici con transazione esterna richiedono un provider con savepoint SQL Server; " +
                            "per altri provider usare una transazione gestita dal repository.");

                    _transaction = externalTransaction;
                    _savepoint = "PBR" + Guid.NewGuid().ToString("N").Substring(0, 20);
                    _sqlExternal.Save(_savepoint);
                }
            }

            public void Commit()
            {
                if (_ownsTransaction)
                    _transaction.Commit();
                // Do not commit transactions supplied by the caller.
                _completed = true;
            }

            public void Dispose()
            {
                try
                {
                    if (!_completed)
                    {
                        if (_ownsTransaction)
                            _transaction.Rollback();
                        else
                            _sqlExternal.Rollback(_savepoint);
                    }
                }
                finally
                {
                    if (_ownsTransaction)
                        _transaction.Dispose();
                }
            }
        }

        /// <summary>
        /// The caller owns an external transaction; changes to model snapshots
        /// cannot be declared committed until the caller commits. Do not run
        /// staged state updates for external transactions.
        /// </summary>
        /// <summary>
        /// Once an owned transaction is committed, a failure while synchronizing
        /// local snapshots is NOT a database rollback. Report a warning rather
        /// than a failed write, so callers do not retry a committed INSERT.
        /// External transactions are owned by the caller: refresh tracked state
        /// after commit or rollback.
        /// </summary>
        private static void ApplyCommittedBatchState(
            BatchTransactionScope scope, IList<Action> stagedStateUpdates,
            ExecutionResult result)
        {
            if (!scope.OwnsTransaction)
                return;

            try
            {
                foreach (var action in stagedStateUpdates)
                    action();
            }
            catch (Exception ex)
            {
                result.Exception = ex;
                result.ErrorCode = 1;
                result.ResultCode = ExecutionResultCodes.Warning;
                result.ResultMessage =
                    "Scrittura confermata sul database; sincronizzazione locale non riuscita. " +
                    "Ricaricare i dati prima di continuare. " + ex.Message;
            }
        }
    }
}
