using Dapper;
using Dapper.Contrib.Extensions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
//using Passero.Framework.Base;
#nullable enable

namespace Passero.Framework
{
    public partial class Repository<ModelClass>
        where ModelClass : class
    {
        public bool UndoChanges()
        {
            bool restored = ModelItemShadow != null;
            if (restored)
                ModelItem = Utilities.Clone(ModelItemShadow);

            if (AddNewState)
                AddNewState = false;

            return restored;
        }


        private void EnsureUpdateSqlCommandInitialized()
        {
            if (ProviderFeatures == null)
            {
                ProviderFeatures = DbConnection != null
                    ? ProviderFeaturesResolver.FromConnection(DbConnection)
                    : new ProviderFeatures();
            }

            if (string.IsNullOrWhiteSpace(mSqlUpdateCommand))
            {
                SqlUpdateCommand(true);
            }

            if (string.IsNullOrWhiteSpace(mSqlUpdateCommand))
            {
                throw new InvalidOperationException("Il comando SQL di update non è stato inizializzato.");
            }
        }

        private ModelClass ValidateUpdateContext(ModelClass? model)
        {
            if (model == null)
            {
                throw new InvalidOperationException("Nessun modello da aggiornare. Specificare un Model o impostare il modello corrente.");
            }

            if (DbConnection == null)
            {
                throw new InvalidOperationException("La connessione al database non è stata inizializzata.");
            }

            if (EntityProperties == null || EntityProperties.Count == 0)
            {
                throw new InvalidOperationException("Nessuna proprietà disponibile per l'update.");
            }

            if (EntityPrimaryKeys == null || EntityPrimaryKeys.Count == 0)
            {
                throw new InvalidOperationException("Nessuna primary key definita sul modello.");
            }

            DemandSecurityAccess(Passero.Framework.Base.AccessPermission.Write);
            return model;
        }

        private void ValidateUpdateItemsContext(IEnumerable<ModelClass> modelItems, IList<ModelClass> shadows)
        {
            DemandSecurityAccess(Passero.Framework.Base.AccessPermission.Write);

            if (modelItems == null)
            {
                throw new InvalidOperationException("Nessun elenco di elementi da aggiornare.");
            }

            if (DbConnection == null)
            {
                throw new InvalidOperationException("La connessione al database non è stata inizializzata.");
            }

            if (EntityProperties == null || EntityProperties.Count == 0)
            {
                throw new InvalidOperationException("Nessuna proprietà disponibile per l'update.");
            }

            if (EntityPrimaryKeys == null || EntityPrimaryKeys.Count == 0)
            {
                throw new InvalidOperationException("Nessuna primary key definita sul modello.");
            }

            if (shadows == null)
            {
                throw new InvalidOperationException("Nessuno shadow disponibile per l'aggiornamento in batch.");
            }

            if (modelItems.Cast<object>().Count() != shadows.Count)
            {
                throw new InvalidOperationException(
                    "Il numero di elementi da aggiornare non coincide con il numero di shadow disponibili.");
            }
        }


        /// <summary>
        /// Individua lo shadow per la specifica istanza del modello. Uno shadow
        /// del record attualmente selezionato non va riutilizzato per un oggetto
        /// esplicito diverso: questo potrebbe aggiornare una riga sbagliata.
        /// </summary>
        private ModelClass ResolveUpdateShadow(ModelClass model)
        {
            if (ReferenceEquals(model, _ModelItem))
                return _ModelItemShadow ?? model;

            if (_ModelItems != null && _ModelItemsShadow != null)
            {
                for (int i = 0; i < Math.Min(_ModelItems.Count, _ModelItemsShadow.Count); i++)
                {
                    if (ReferenceEquals(_ModelItems[i], model))
                        return _ModelItemsShadow[i] ?? model;
                }
            }

            // Modello detached: non possiamo dedurre una PK precedente.
            // Il WHERE usa la sua stessa PK, evitando quella del record corrente.
            return model;
        }

        private DynamicParameters CreateUpdateParameters(ModelClass model, ModelClass? shadowSource = null)
        {
            var parameters = new DynamicParameters();
            for (int i = 0; i < EntityProperties.Count; i++)
            {
                var prop = EntityProperties[i];
                parameters.Add(prop.Name, prop.GetValue(model));
            }

            var effectiveShadowSource = shadowSource ?? ResolveUpdateShadow(model);
            for (int i = 0; i < EntityPrimaryKeys.Count; i++)
            {
                var prop = EntityPrimaryKeys[i];
                var shadowValue = prop.GetValue(effectiveShadowSource);
                if (shadowValue == null || shadowValue == DBNull.Value)
                    throw new InvalidOperationException(
                        $"Il valore della primary key '{prop.Name}' non è disponibile per il WHERE.");

                parameters.Add($"{prop.Name}_shadow", shadowValue);
            }

            return parameters;
        }

        private void SyncAfterSingleUpdate(ModelClass model)
        {
            if (ReferenceEquals(model, _ModelItem))
                _ModelItemShadow = Utilities.Clone(model);

            if (_ModelItems != null && _ModelItemsShadow != null)
            {
                for (int i = 0; i < Math.Min(_ModelItems.Count, _ModelItemsShadow.Count); i++)
                {
                    if (ReferenceEquals(_ModelItems[i], model))
                    {
                        _ModelItemsShadow[i] = Utilities.Clone(model);
                        break;
                    }
                }
            }

            if (ViewModel != null && ReferenceEquals(model, _ModelItem))
                ViewModel.ModelItemShadow = _ModelItemShadow;
        }

        /// <summary>
        /// Updates the item using a parameterized SQL command that respects column name mappings.
        /// </summary>
        /// <param name="Model">The model item.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns></returns>
        /// 
        public ExecutionResult UpdateItem(ModelClass? Model = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
            => UpdateItemWithShadow(Model, null, Transaction, CommandTimeout);

        private ExecutionResult UpdateItemWithShadow(ModelClass? Model, ModelClass? originalShadow,
            IDbTransaction? Transaction, int? CommandTimeout)
        {
            var ER = new ExecutionResult($"{mClassName}.UpdateItem()");

            try
            {
                if (Model == null) Model = _ModelItem;
                if (Transaction == null) Transaction = DbTransaction;
                if (CommandTimeout == null) CommandTimeout = DbCommandTimeout;

                Model = ValidateUpdateContext(Model);
                EnsureUpdateSqlCommandInitialized();

                var parameters = CreateUpdateParameters(Model, originalShadow);

                int result = DbConnection.Execute(
                    mSqlUpdateCommand,
                    parameters,
                    Transaction,
                    CommandTimeout,
                    CommandType.Text);

                ER.Value = result;

                if (result > 0)
                {
                    SyncAfterSingleUpdate(Model);
                    ER.ResultCode = ExecutionResultCodes.Success;
                    ER.ResultMessage = "Aggiornamento eseguito correttamente.";
                }
                else
                {
                    ER.ResultCode = ExecutionResultCodes.Warning;
                    ER.ResultMessage = "Nessuna riga aggiornata.";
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
        /// Updates the item asynchronously using a parameterized SQL command that respects column name mappings.
        /// </summary>
        /// <param name="Model">The model.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        public Task<ExecutionResult> UpdateItemAsync(ModelClass? Model = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
            => UpdateItemWithShadowAsync(Model, null, Transaction, CommandTimeout);

        private async Task<ExecutionResult> UpdateItemWithShadowAsync(ModelClass? Model, ModelClass? originalShadow,
            IDbTransaction? Transaction, int? CommandTimeout)
        {
            var ER = new ExecutionResult($"{mClassName}.UpdateItemAsync()");

            try
            {
                if (Model == null) Model = _ModelItem;
                if (Transaction == null) Transaction = DbTransaction;
                if (CommandTimeout == null) CommandTimeout = DbCommandTimeout;

                Model = ValidateUpdateContext(Model);
                EnsureUpdateSqlCommandInitialized();

                var parameters = CreateUpdateParameters(Model, originalShadow);

                int result = await DbConnection.ExecuteAsync(
                    mSqlUpdateCommand,
                    parameters,
                    Transaction,
                    CommandTimeout,
                    CommandType.Text);

                ER.Value = result;

                if (result > 0)
                {
                    SyncAfterSingleUpdate(Model);
                    ER.ResultCode = ExecutionResultCodes.Success;
                    ER.ResultMessage = "Aggiornamento eseguito correttamente.";
                }
                else
                {
                    ER.ResultCode = ExecutionResultCodes.Warning;
                    ER.ResultMessage = "Nessuna riga aggiornata.";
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
        /// Updates the item asynchronously.
        /// </summary>
        /// <param name="Model">The model.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        public async Task<ExecutionResult> UpdateItemContribAsync(ModelClass? Model = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.UpdateItemAsync()");
            bool result = false;
            DemandSecurityAccess(Passero.Framework.Base.AccessPermission.Write);

            if (Model == null)
            {
                Model = _ModelItem;
            }
            if (Transaction == null)
            {
                Transaction = DbTransaction;
            }
            if (CommandTimeout == null)
            {
                CommandTimeout = DbCommandTimeout;
            }

            try
            {
                result = await DbConnection.UpdateAsync(Model, Transaction, CommandTimeout);
                if (result)
                {
                    SyncAfterSingleUpdate(Model);
                }
                ER.Value = result;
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
        /// Updates the items asynchronously.
        /// </summary>
        /// <param name="ModelItems">The model items.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the execution result.</returns>
        /// 
        public Task<ExecutionResult> UpdateItemsAsync(IEnumerable<ModelClass>? ModelItems = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
            => UpdateItemsCoreAsync(ModelItems, null, Transaction, CommandTimeout);

        private async Task<ExecutionResult> UpdateItemsCoreAsync(IEnumerable<ModelClass>? ModelItems, IEnumerable<ModelClass>? ProvidedShadows, IDbTransaction? Transaction, int? CommandTimeout)
        {
            var er = new ExecutionResult($"{mClassName}.UpdateItemsAsync()");
            try
            {
                var items = (ModelItems ?? this.ModelItems ?? Enumerable.Empty<ModelClass>()).ToList();
                var shadows = (ProvidedShadows ?? this.ModelItemsShadow) as IList<ModelClass> ?? (ProvidedShadows?.ToList() ?? new List<ModelClass>());
                ValidateUpdateItemsContext(items, shadows);
                EnsureUpdateSqlCommandInitialized();

                int affected = 0;
                using (var scope = new BatchTransactionScope(DbConnection, Transaction ?? DbTransaction))
                {
                    var pending = new List<Action>();
                    for (int i = 0; i < items.Count; i++)
                    {
                        var item = items[i];
                        var shadow = shadows[i] ?? throw new InvalidOperationException(
                            "Shadow mancante per l'elemento " + i);
                        if (_compareFunc(item, shadow))
                            continue;

                        ValidateUpdateContext(item);
                        var parameters = CreateUpdateParameters(item, shadow);
                        int changed = await DbConnection.ExecuteAsync(
                            mSqlUpdateCommand, parameters, scope.Transaction,
                            CommandTimeout ?? DbCommandTimeout, CommandType.Text);

                        // Same principle as EF Core: an expected UPDATE that affects no
                        // row aborts the entire SaveChanges-like unit of work.
                        if (changed != 1)
                            throw new DBConcurrencyException(
                                "UPDATE batch: attesa una riga per elemento " + i +
                                ", righe interessate: " + changed);

                        affected += changed;
                        // An explicit batch may contain detached items or a
                        // different order from the repository's tracked list.
                        // Never overwrite a snapshot by the caller's position.
                        pending.Add(() => SyncAfterSingleUpdate(item));
                    }
                    scope.Commit();
                    ApplyCommittedBatchState(scope, pending, er);
                }

                er.Value = affected;
                if (er.Exception == null)
                {
                    er.ResultCode = affected > 0 ? ExecutionResultCodes.Success : ExecutionResultCodes.Warning;
                    er.ResultMessage = affected > 0
                        ? "Aggiornamenti eseguiti correttamente."
                        : "Nessuna riga da aggiornare.";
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

        public Task<ExecutionResult> UpdateItemsExAsync(IEnumerable<ModelClass>? ModelItems = null, IEnumerable<ModelClass>? ModelItemsShadow = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return UpdateItemsCoreAsync(ModelItems, ModelItemsShadow, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Compatibility wrapper for <see cref="UpdateItem(ModelClass, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="Model">The model to update.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>The execution result from the core update flow.</returns>
        public ExecutionResult UpdateItemContrib(ModelClass? Model = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return UpdateItem(Model, Transaction, CommandTimeout);
        }

        private static readonly ConcurrentDictionary<Type, List<PropertyInfo>> _entityPropertiesCache = new();
        private static readonly ConcurrentDictionary<Type, List<PropertyInfo>> _entityPrimaryKeysCache = new();
        private List<PropertyInfo> _entityProperties;
        private List<PropertyInfo> _entityPrimaryKeys;
        /// <summary>
        /// The entity properties
        /// </summary>
        /// 
        public List<PropertyInfo> EntityProperties
        {
            get
            {
                if (_entityProperties == null)
                {
                    _entityProperties = _entityPropertiesCache.GetOrAdd(typeof(ModelClass), type =>
                            Utilities.GetModelPropertiesInfo(type, true));
                }
                return _entityProperties;
            }
            set
            {
                _entityProperties = value;
                _entityPropertiesCache[typeof(ModelClass)] = value; // Aggiorna il cache
            }
        }
        //public List<PropertyInfo> EntityProperties = DapperHelper.Utilities.GetPropertiesInfo(typeof(ModelClass), true);

        /// <summary>
        /// The entity primary keys
        /// </summary>
        public List<PropertyInfo> EntityPrimaryKeys
        {
            get
            {
                if (_entityPrimaryKeys == null)
                {
                    _entityPrimaryKeys = _entityPrimaryKeysCache.GetOrAdd(typeof(ModelClass), type =>
                        Utilities.GetModelPrimaryKeysPropertiesInfo(type));
                }
                return _entityPrimaryKeys;
            }
            set
            {
                _entityPrimaryKeys = value;
                _entityPrimaryKeysCache[typeof(ModelClass)] = value; // Aggiorna il cache
            }
        }
        //public List<PropertyInfo> EntityPrimaryKeys = DapperHelper.Utilities.GetPrimaryKeysPropertiesInfo(typeof(ModelClass));



        /// <summary>
        /// The m SQL update command
        /// </summary>
        private string mSqlUpdateCommand;
        /// <summary>
        /// SQLs the update command.
        /// </summary>
        /// <param name="Refresh">if set to <c>true</c> [refresh].</param>
        /// <returns></returns>
        public string SqlUpdateCommand(bool Refresh = false)
        {
            if (Refresh)
            {
                mSqlUpdateCommand = Utilities.GetUpdateSqlCommand(typeof(ModelClass),ProviderFeatures );
                EntityPrimaryKeys = Utilities.GetModelPrimaryKeysPropertiesInfo(typeof(ModelClass));
                EntityProperties = Utilities.GetModelPropertiesInfo(typeof(ModelClass), true);
            }
            return mSqlUpdateCommand;
        }

        public string SqlInsertCommand(bool Refresh = false)
        {
            if (Refresh)
            {
                mSqlInsertCommand = Utilities.GetInsertSqlCommand(typeof(ModelClass), ProviderFeatures);
                EntityPrimaryKeys = Utilities.GetModelPrimaryKeysPropertiesInfo(typeof(ModelClass));
                EntityProperties = Utilities.GetModelPropertiesInfo(typeof(ModelClass), true);
            }
            return mSqlInsertCommand;
        }

        public string SqlDeleteCommand(bool Refresh = false)
        {
            if (Refresh)
            {
                mSqlDeleteCommand  = Utilities.GetDeleteSqlCommand(typeof(ModelClass), ProviderFeatures);
                EntityPrimaryKeys = Utilities.GetModelPrimaryKeysPropertiesInfo(typeof(ModelClass));
                EntityProperties = Utilities.GetModelPropertiesInfo(typeof(ModelClass), true);
            }
            return mSqlDeleteCommand;
        }


        /// <summary>
        /// Compatibility overload that preserves the legacy signature and delegates to <see cref="UpdateItem(ModelClass, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="Model">The model to update.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>The execution result from the core update flow.</returns>
        public ExecutionResult UpdateItemEx(ModelClass? Model = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return UpdateItem(Model, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Compatibility overload that preserves the legacy shadow-aware signature and delegates to <see cref="UpdateItem(ModelClass, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="Model">The model to update.</param>
        /// <param name="ModelItemShadow">The shadow state used as the comparison key.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>The execution result from the core update flow.</returns>
        public ExecutionResult UpdateItemEx(ModelClass? Model = null, ModelClass? ModelItemShadow = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
            => UpdateItemWithShadow(Model, ModelItemShadow, Transaction, CommandTimeout);

        /// <summary>
        /// Compatibility overload for the async update path that preserves the legacy shadow-aware signature and delegates to <see cref="UpdateItemAsync(ModelClass, IDbTransaction, int?)"/>.
        /// </summary>
        /// <param name="Model">The model to update.</param>
        /// <param name="ModelItemShadow">The shadow state used as the comparison key.</param>
        /// <param name="Transaction">The transaction.</param>
        /// <param name="CommandTimeout">The command timeout.</param>
        /// <returns>The execution result from the core async update flow.</returns>
        public Task<ExecutionResult> UpdateItemExAsync(ModelClass? Model = null, ModelClass? ModelItemShadow = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
            => UpdateItemWithShadowAsync(Model, ModelItemShadow, Transaction, CommandTimeout);

        public ExecutionResult UpdateItems(IEnumerable<ModelClass>? ModelItems = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
            => UpdateItemsCore(ModelItems, null, Transaction, CommandTimeout);

        private ExecutionResult UpdateItemsCore(IEnumerable<ModelClass>? ModelItems, IEnumerable<ModelClass>? ProvidedShadows, IDbTransaction? Transaction, int? CommandTimeout)
        {
            var er = new ExecutionResult($"{mClassName}.UpdateItems()");
            try
            {
                var items = (ModelItems ?? this.ModelItems ?? Enumerable.Empty<ModelClass>()).ToList();
                var shadows = (ProvidedShadows ?? this.ModelItemsShadow) as IList<ModelClass> ?? (ProvidedShadows?.ToList() ?? new List<ModelClass>());
                ValidateUpdateItemsContext(items, shadows);
                EnsureUpdateSqlCommandInitialized();

                int affected = 0;
                using (var scope = new BatchTransactionScope(DbConnection, Transaction ?? DbTransaction))
                {
                    var pending = new List<Action>();
                    for (int i = 0; i < items.Count; i++)
                    {
                        var item = items[i];
                        var shadow = shadows[i] ?? throw new InvalidOperationException(
                            "Shadow mancante per l'elemento " + i);
                        if (_compareFunc(item, shadow))
                            continue;

                        ValidateUpdateContext(item);
                        var parameters = CreateUpdateParameters(item, shadow);
                        int changed = DbConnection.Execute(
                            mSqlUpdateCommand, parameters, scope.Transaction,
                            CommandTimeout ?? DbCommandTimeout, CommandType.Text);

                        // Same principle as EF Core: an expected UPDATE that affects no
                        // row aborts the entire SaveChanges-like unit of work.
                        if (changed != 1)
                            throw new DBConcurrencyException(
                                "UPDATE batch: attesa una riga per elemento " + i +
                                ", righe interessate: " + changed);

                        affected += changed;
                        // An explicit batch may contain detached items or a
                        // different order from the repository's tracked list.
                        // Never overwrite a snapshot by the caller's position.
                        pending.Add(() => SyncAfterSingleUpdate(item));
                    }
                    scope.Commit();
                    ApplyCommittedBatchState(scope, pending, er);
                }

                er.Value = affected;
                if (er.Exception == null)
                {
                    er.ResultCode = affected > 0 ? ExecutionResultCodes.Success : ExecutionResultCodes.Warning;
                    er.ResultMessage = affected > 0
                        ? "Aggiornamenti eseguiti correttamente."
                        : "Nessuna riga da aggiornare.";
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

        public ExecutionResult UpdateItemsEx(IEnumerable<ModelClass>? ModelItems = null, IEnumerable<ModelClass>? ModelItemsShadow = null, IDbTransaction? Transaction = null, int? CommandTimeout = null)
        {
            return UpdateItemsCore(ModelItems, ModelItemsShadow, Transaction, CommandTimeout);
        }

        /// <summary>
        /// Gets the empty model item.
        /// </summary>
        /// <returns></returns>
        public ModelClass GetEmptyModelItem()
        {
            return (ModelClass)Activator.CreateInstance(typeof(ModelClass));
        }


        /// <summary>
        /// The m SQL delete command
        /// </summary>
    }
}
