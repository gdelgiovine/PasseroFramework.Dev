using Dapper;
using Dapper.Contrib.Extensions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
//using Passero.Framework.Base;
#nullable enable

namespace Passero.Framework
{
    public partial class Repository<ModelClass>
        where ModelClass : class
    {
        private string mSqlDeleteCommand;

        private void EnsureDeleteSqlCommandInitialized()
        {
            if (ProviderFeatures == null)
            {
                ProviderFeatures = DbConnection != null
                    ? ProviderFeaturesResolver.FromConnection(DbConnection)
                    : new ProviderFeatures();
            }

            if (string.IsNullOrWhiteSpace(mSqlDeleteCommand))
            {
                SqlDeleteCommand(true);
            }

            if (string.IsNullOrWhiteSpace(mSqlDeleteCommand))
            {
                throw new InvalidOperationException("Il comando SQL di delete non è stato inizializzato.");
            }
        }

        private ModelClass ValidateDeleteContext(ModelClass? model)
        {
            if (model == null)
            {
                throw new InvalidOperationException("Nessun modello da eliminare. Specificare un Model o impostare il modello corrente.");
            }

            if (DbConnection == null)
            {
                throw new InvalidOperationException("La connessione al database non è stata inizializzata.");
            }

            if (EntityPrimaryKeys == null || EntityPrimaryKeys.Count == 0)
            {
                throw new InvalidOperationException("Nessuna primary key definita sul modello.");
            }

            DemandSecurityAccess(Passero.Framework.Base.AccessPermission.Delete);
            return model;
        }

        private DynamicParameters CreateDeleteParameters(ModelClass model)
        {
            var parameters = new DynamicParameters();

            for (int i = 0; i < EntityPrimaryKeys.Count; i++)
            {
                var prop = EntityPrimaryKeys[i];
                parameters.Add(prop.Name, prop.GetValue(model));
            }

            return parameters;
        }

        /// <summary>
        /// Confronta esclusivamente la chiave primaria, anche composita.
        /// Il confronto completo dell'oggetto non è affidabile dopo modifiche locali
        /// ai campi non chiave.
        /// </summary>
        private bool HasSamePrimaryKey(ModelClass left, ModelClass right)
        {
            if (left == null || right == null || EntityPrimaryKeys == null || EntityPrimaryKeys.Count == 0)
                return false;

            return EntityPrimaryKeys.All(key =>
            {
                var a = key.GetValue(left);
                var b = key.GetValue(right);
                return a != null && b != null && Equals(a, b);
            });
        }

        private bool SyncAfterDelete(ModelClass model)
        {
            if (model == null)
                return false;

            int removedIndex = _ModelItems == null
                ? -1
                : _ModelItems.ToList().FindIndex(item => HasSamePrimaryKey(item, model));

            bool selectedWasDeleted = _ModelItem != null && HasSamePrimaryKey(_ModelItem, model);
            if (removedIndex >= 0)
                _ModelItems.RemoveAt(removedIndex);

            // Shadows correspond to the collection by position; removing by
            // full value equality would leave a stale key snapshot behind.
            if (_ModelItemsShadow != null)
            {
                if (removedIndex >= 0 && removedIndex < _ModelItemsShadow.Count)
                    _ModelItemsShadow.RemoveAt(removedIndex);
                else
                {
                    int shadowIndex = _ModelItemsShadow.ToList().FindIndex(item => HasSamePrimaryKey(item, model));
                    if (shadowIndex >= 0)
                        _ModelItemsShadow.RemoveAt(shadowIndex);
                }
            }

            if (_ModelItems == null || _ModelItems.Count == 0)
            {
                _CurrentModelItemIndex = -1;
                _ModelItem = null;
                _ModelItemShadow = null;
            }
            else if (selectedWasDeleted)
            {
                _CurrentModelItemIndex = Math.Min(Math.Max(removedIndex, 0), _ModelItems.Count - 1);
                _ModelItem = _ModelItems[_CurrentModelItemIndex];
                SyncCurrentShadowForIndex(_CurrentModelItemIndex);
            }
            else if (removedIndex >= 0)
            {
                if (_CurrentModelItemIndex > removedIndex)
                    _CurrentModelItemIndex--;
                if (_CurrentModelItemIndex >= _ModelItems.Count)
                    _CurrentModelItemIndex = _ModelItems.Count - 1;
                if (_CurrentModelItemIndex >= 0)
                {
                    _ModelItem = _ModelItems[_CurrentModelItemIndex];
                    SyncCurrentShadowForIndex(_CurrentModelItemIndex);
                }
            }

            if (ViewModel != null)
            {
                ViewModel.ModelItems = _ModelItems;
                ViewModel.ModelItemsShadow = _ModelItemsShadow;
                ViewModel.ModelItem = _ModelItem;
                ViewModel.ModelItemShadow = _ModelItemShadow;
            }

            return removedIndex >= 0;
        }

        private void SyncAfterDeleteBatch(IEnumerable<ModelClass> models)
        {
            if (models == null)
            {
                return;
            }

            foreach (var model in models)
            {
                SyncAfterDelete(model);
            }
        }

        /// <summary>
        /// Deletes the item using a parameterized SQL command that respects column name mappings.
        /// </summary>
        /// <param name="ModelItem">The model item.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns></returns>
        public ExecutionResult DeleteItem(ModelClass? ModelItem = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.DeleteItem()");

            try
            {
                if (ModelItem == null)
                {
                    ModelItem = _ModelItem;
                }
                if (Transaction == null)
                {
                    Transaction = DbTransaction;
                }
                if (CommandTimeout == null)
                {
                    CommandTimeout = DbCommandTimeout;
                }

                ModelItem = ValidateDeleteContext(ModelItem);
                EnsureDeleteSqlCommandInitialized();

                var parameters = CreateDeleteParameters(ModelItem);
                int affected = DbConnection.Execute(mSqlDeleteCommand, parameters, Transaction, CommandTimeout, CommandType.Text);

                ER.Value = affected;

                if (affected > 0)
                {
                    SyncAfterDelete(ModelItem);
                    ER.ResultCode = ExecutionResultCodes.Success;
                    ER.ResultMessage = "Elemento eliminato correttamente.";
                }
                else
                {
                    ER.ResultCode = ExecutionResultCodes.Warning;
                    ER.ResultMessage = "Nessuna riga eliminata.";
                }
            }
            catch (Exception ex)
            {
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                ER.ResultCode = ExecutionResultCodes.Failed;
                HandleException(ER);
            }

            LastExecutionResult = ER;
            return ER;
        }

        /// <summary>
        /// Deletes the item asynchronously using a parameterized SQL command that respects column name mappings.
        /// </summary>
        /// <param name="ModelItem">The model item.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        public async Task<ExecutionResult> DeleteItemAsync(ModelClass? ModelItem = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.DeleteItemAsync()");

            try
            {
                if (ModelItem == null)
                {
                    ModelItem = _ModelItem;
                }
                if (Transaction == null)
                {
                    Transaction = DbTransaction;
                }
                if (CommandTimeout == null)
                {
                    CommandTimeout = DbCommandTimeout;
                }

                ModelItem = ValidateDeleteContext(ModelItem);
                EnsureDeleteSqlCommandInitialized();

                var parameters = CreateDeleteParameters(ModelItem);
                int affected = await DbConnection.ExecuteAsync(mSqlDeleteCommand, parameters, Transaction, CommandTimeout, CommandType.Text);

                ER.Value = affected;

                if (affected > 0)
                {
                    SyncAfterDelete(ModelItem);
                    ER.ResultCode = ExecutionResultCodes.Success;
                    ER.ResultMessage = "Elemento eliminato correttamente.";
                }
                else
                {
                    ER.ResultCode = ExecutionResultCodes.Warning;
                    ER.ResultMessage = "Nessuna riga eliminata.";
                }
            }
            catch (Exception ex)
            {
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                ER.ResultCode = ExecutionResultCodes.Failed;
                HandleException(ER);
            }

            LastExecutionResult = ER;
            return ER;
        }

        /// <summary>
        /// Deletes multiple items using a parameterized SQL command that respects column name mappings.
        /// <see cref="ExecutionResult.Value"/> contains the count of deleted rows.
        /// </summary>
        /// <param name="ModelItems">The model items.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns></returns>
        public ExecutionResult DeleteItems(IEnumerable<ModelClass> ModelItems, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            var er = new ExecutionResult($"{mClassName}.DeleteItems()");
            try
            {
                var items = (ModelItems ?? this.ModelItems ?? Enumerable.Empty<ModelClass>())
                    .Where(x => x != null).ToList();
                if (items.Count == 0)
                    throw new InvalidOperationException("Nessun elemento da eliminare.");
                foreach (var item in items)
                    ValidateDeleteContext(item);
                EnsureDeleteSqlCommandInitialized();

                int deleted = 0;
                using (var scope = new BatchTransactionScope(DbConnection, Transaction ?? DbTransaction))
                {
                    foreach (var item in items)
                    {
                        var parameters = CreateDeleteParameters(item);
                        int changed = DbConnection.Execute(
                            mSqlDeleteCommand, parameters, scope.Transaction,
                            CommandTimeout ?? DbCommandTimeout, CommandType.Text);
                        if (changed != 1)
                            throw new DBConcurrencyException(
                                "DELETE batch: attesa una riga, interessate " + changed);
                        deleted += changed;
                    }

                    scope.Commit();
                    // A local refresh failure after COMMIT must not be
                    // reported as a failed DELETE: the rows are already gone.
                    ApplyCommittedBatchState(scope,
                        new List<Action> { () => SyncAfterDeleteBatch(items) }, er);
                }

                er.Value = deleted;
                if (er.Exception == null)
                {
                    er.ResultCode = ExecutionResultCodes.Success;
                    er.ResultMessage = $"Eliminati {deleted} elementi.";
                }
            }
            catch (Exception ex)
            {
                er.Exception = ex;
                er.ResultMessage = ex.Message;
                er.ErrorCode = 1;
                er.ResultCode = ExecutionResultCodes.Failed;
                er.Value = 0;
                HandleException(er);
            }
            LastExecutionResult = er;
            return er;
        }

        /// <summary>
        /// Deletes multiple items asynchronously using a parameterized SQL command that respects column name mappings.
        /// <see cref="ExecutionResult.Value"/> contains the count of deleted rows.
        /// </summary>
        /// <param name="ModelItems">The model items.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        public async Task<ExecutionResult> DeleteItemsAsync(IEnumerable<ModelClass> ModelItems, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            var er = new ExecutionResult($"{mClassName}.DeleteItemsAsync()");
            try
            {
                var items = (ModelItems ?? this.ModelItems ?? Enumerable.Empty<ModelClass>())
                    .Where(x => x != null).ToList();
                if (items.Count == 0)
                    throw new InvalidOperationException("Nessun elemento da eliminare.");
                foreach (var item in items)
                    ValidateDeleteContext(item);
                EnsureDeleteSqlCommandInitialized();

                int deleted = 0;
                using (var scope = new BatchTransactionScope(DbConnection, Transaction ?? DbTransaction))
                {
                    foreach (var item in items)
                    {
                        var parameters = CreateDeleteParameters(item);
                        int changed = await DbConnection.ExecuteAsync(
                            mSqlDeleteCommand, parameters, scope.Transaction,
                            CommandTimeout ?? DbCommandTimeout, CommandType.Text);
                        if (changed != 1)
                            throw new DBConcurrencyException(
                                "DELETE batch: attesa una riga, interessate " + changed);
                        deleted += changed;
                    }

                    scope.Commit();
                    // A local refresh failure after COMMIT must not be
                    // reported as a failed DELETE: the rows are already gone.
                    ApplyCommittedBatchState(scope,
                        new List<Action> { () => SyncAfterDeleteBatch(items) }, er);
                }

                er.Value = deleted;
                if (er.Exception == null)
                {
                    er.ResultCode = ExecutionResultCodes.Success;
                    er.ResultMessage = $"Eliminati {deleted} elementi.";
                }
            }
            catch (Exception ex)
            {
                er.Exception = ex;
                er.ResultMessage = ex.Message;
                er.ErrorCode = 1;
                er.ResultCode = ExecutionResultCodes.Failed;
                er.Value = 0;
                HandleException(er);
            }
            LastExecutionResult = er;
            return er;
        }

        /// <summary>
        /// Compatibility wrapper for <see cref="DeleteItem(ModelClass, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="ModelItem">The model item to delete.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>The execution result from the core delete flow.</returns>
        public ExecutionResult DeleteItemContrib(ModelClass? ModelItem = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return DeleteItem(ModelItem, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Compatibility wrapper for <see cref="DeleteItems(IEnumerable{ModelClass}, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="ModelItems">The model items to delete.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>The execution result from the core batch delete flow.</returns>
        public ExecutionResult DeleteItemsContrib(IEnumerable<ModelClass> ModelItems, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return DeleteItems(ModelItems, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Compatibility wrapper for <see cref="DeleteItemAsync(ModelClass, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="ModelItem">The model item to delete.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        public async Task<ExecutionResult> DeleteItemContribAsync(ModelClass? ModelItem = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return await DeleteItemAsync(ModelItem, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Compatibility wrapper for <see cref="DeleteItemsAsync(IEnumerable{ModelClass}, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="ModelItems">The model items to delete.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        public async Task<ExecutionResult> DeleteItemsContribAsync(IEnumerable<ModelClass> ModelItems, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return await DeleteItemsAsync(ModelItems, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Gets or sets the default SQL query.
        /// </summary>
        /// <value>
        /// The default SQL query.
        /// </value>
    }
}
