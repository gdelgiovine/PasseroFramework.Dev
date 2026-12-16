using System;
using System.Data;
using System.Threading.Tasks;
//using Passero.Framework.Base;
#nullable enable

namespace Passero.Framework
{
    public partial class Repository<ModelClass>
        where ModelClass : class
    {
        /// <summary>
        /// Esegue un'operazione transazionale. Si ritenta soltanto in presenza
        /// di un deadlock SQL Server (1205); gli errori applicativi non sono
        /// ritentabili. L'operazione deve essere idempotente rispetto agli
        /// eventuali effetti esterni alla transazione SQL.
        /// </summary>
        public async Task<ExecutionResult> ExecuteInTransactionScope(
            Func<IDbTransaction, Task> operation,
            IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
            int retryCount = 3)
        {
            if (operation == null)
                throw new ArgumentNullException(nameof(operation));
            if (retryCount < 1)
                throw new ArgumentOutOfRangeException(nameof(retryCount), "retryCount deve essere almeno 1.");
            if (DbConnection == null)
                throw new InvalidOperationException("La connessione al database non è stata inizializzata.");

            var er = new ExecutionResult($"{mClassName}.ExecuteInTransactionScope()");
            for (int i = 0; i < retryCount; i++)
            {
                try
                {
                    if (DbConnection.State != ConnectionState.Open)
                        DbConnection.Open();

                    using (var transaction = DbConnection.BeginTransaction(isolationLevel))
                    {
                        await operation(transaction);
                        transaction.Commit();
                    }
                    er.ResultCode = ExecutionResultCodes.Success;
                    return er;
                }
                catch (Microsoft.Data.SqlClient.SqlException ex)
                    when (ex.Number == 1205 && i < retryCount - 1)
                {
                    // SQL Server chooses the deadlock victim and rolls back
                    // its transaction. Never retry arbitrary exceptions.
                    await Task.Delay(100 * (i + 1));
                }
                catch (Exception ex)
                {
                    er.Exception = ex;
                    er.ResultCode = ExecutionResultCodes.Failed;
                    er.ResultMessage = ex.Message;
                    er.ErrorCode = 1;
                    LastExecutionResult = er;
                    HandleException(er);
                    return er;
                }
            }
            return er;
        }

    }
}
