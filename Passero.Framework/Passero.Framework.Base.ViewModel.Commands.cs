using FastDeepCloner;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using Wisej.Web;

namespace Passero.Framework
{
    public partial class ViewModel<ModelClass> : INotifyPropertyChanged, INotifyPropertyChanging where ModelClass : class
    {
        private bool HasRepository()
        {
            return Repository != null;
        }

        private ModelClass ResolveCommandItem(ModelClass item, bool readControls = false)
        {
            if (item == null)
            {
                item = ModelItem;
            }

            if (mDataBindingMode == DataBindingMode.BindingSource && BindingSource != null)
            {
                BindingSource.EndEdit();
                if (BindingSource.Current != null)
                {
                    item = (ModelClass)BindingSource.Current;
                    ModelItem = item;
                }
            }
            else if (mDataBindingMode == DataBindingMode.Passero && readControls && AutoReadControls)
            {
                ReadControls();
            }

            return item;
        }

        private void ApplyBindingEndState(bool writeControls = false, bool resetCurrentItem = false)
        {
            switch (mDataBindingMode)
            {
                case DataBindingMode.None:
                    break;
                case DataBindingMode.Passero:
                    if (writeControls && AutoWriteControls)
                    {
                        WriteControls();
                    }
                    break;
                case DataBindingMode.BindingSource:
                    if (resetCurrentItem && BindingSource != null)
                    {
                        BindingSource.ResetCurrentItem();
                    }
                    break;
            }
        }

        /// <summary>
        /// Undoes the changes.
        /// </summary>
        /// <param name="AllItems">if set to <c>true</c> [all items].</param>
        /// <returns></returns>
        public ExecutionResult UndoChanges(bool AllItems = false)
        {
            var ER = new ExecutionResult($"{mClassName}.UndoChanges()");

            if (!RaiseRequest(UndoRequest))
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ResultMessage = "UndoChanges cancelled by UndoRequest handler.";
                LastExecutionResult = ER;
                return ER;
            }

            try
            {
                var items = ModelItems;
                var shadows = ModelItemsShadow;
                int currentIndex = CurrentModelItemIndex;
                bool cancelNew = AddNewState;
                int restoreIndex = cancelNew && AddNewCurrentModelItemIndex >= 0
                    ? AddNewCurrentModelItemIndex : currentIndex;

                // Cancel the pending edit before changing the underlying collection.
                // In BindingSource mode CancelEdit can remove a pending AddNew row.
                if (mDataBindingMode == DataBindingMode.BindingSource)
                    mBindingSource?.CancelEdit();

                if (AllItems)
                {
                    var restored = new List<ModelClass>();
                    if (shadows != null)
                    {
                        foreach (var original in shadows)
                            restored.Add(original == null ? null : Utilities.Clone(original));
                    }
                    ModelItems = restored;
                }
                else if (cancelNew)
                {
                    // AddNew in None/Passero mode does not add an item to ModelItems.
                    // Never remove the last unrelated row as a side effect of Undo.
                    var pendingItem = ModelItem;
                    if (items != null && pendingItem != null)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (ReferenceEquals(items[i], pendingItem))
                            {
                                items.RemoveAt(i);
                                if (i < restoreIndex)
                                    restoreIndex--;
                                break;
                            }
                        }
                    }
                }
                else if (currentIndex >= 0 && items != null && currentIndex < items.Count)
                {
                    // Restore ONLY the selected item. Other edited rows retain both
                    // their values and object identities, including unsaved edits.
                    var original = shadows != null && currentIndex < shadows.Count
                        ? shadows[currentIndex] : ModelItemShadow;
                    if (original == null)
                    {
                        ER.ResultCode = ExecutionResultCodes.Failed;
                        ER.ResultMessage = "Original snapshot not available for the selected item.";
                        LastExecutionResult = ER;
                        return ER;
                    }
                    items[currentIndex] = Utilities.Clone(original);
                }
                else if (ModelItemShadow != null)
                {
                    // Standalone model with no selected collection index.
                    // Do not alter unrelated collection elements.
                    ModelItem = Utilities.Clone(ModelItemShadow);
                }

                if (cancelNew)
                {
                    SetAddNewState(false, true);
                    Repository.AddNewCurrentModelItemIndex = -1;
                }

                var finalItems = ModelItems;
                if (restoreIndex >= 0 && finalItems != null && restoreIndex < finalItems.Count)
                {
                    Repository.CurrentModelItemIndex = restoreIndex;
                }
                else if (currentIndex >= 0 || cancelNew || AllItems)
                {
                    // Clear a selection whose row was cancelled or removed.
                    // With no selected index, keep a restored standalone ModelItem.
                    Repository.CurrentModelItemIndex = -1;
                }
                SyncViewModelStateFromRepository();

                if (mDataBindingMode == DataBindingMode.BindingSource && mBindingSource != null)
                {
                    mBindingSource.DataSource = ModelItems;
                    if (Repository.CurrentModelItemIndex >= 0)
                        mBindingSource.Position = Repository.CurrentModelItemIndex;
                }
                else if (mDataBindingMode == DataBindingMode.Passero && AutoWriteControls)
                {
                    WriteControls();
                }

                LastExecutionResult = ER;
                UndoCompleted?.Invoke();
            }
            catch (Exception ex)
            {
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                ER.ResultCode = ExecutionResultCodes.Failed;
                LastExecutionResult = ER;
            }

            return ER;
        }

        /// <summary>
        /// Inserts the item asynchronously.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> InsertItemAsync(ModelClass Item = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.InsertItemAsync()";
            var ER = new ExecutionResult(ERContext);

            try
            {
                if (Item == null)
                {
                    Item = (mDataBindingMode == DataBindingMode.BindingSource &&
                            mBindingSource?.Current is ModelClass boundCurrent)
                        ? boundCurrent : ModelItem;
                }

                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                switch (mDataBindingMode)
                {
                    case DataBindingMode.None:
                        break;
                    case DataBindingMode.Passero:
                        if (AutoReadControls && ReferenceEquals(Item, ModelItem))
                        {
                            ReadControls();
                        }
                        break;
                    case DataBindingMode.BindingSource:
                        BindingSource.EndEdit();
                        // Keep current selection unchanged until persistence succeeds.
                        break;
                    default:
                        break;
                }

                ER = await Repository.InsertItemAsync(Item, DbTransaction, DbCommandTimeout);
                ER.Context = ERContext;

                if (ER.Success)
                {
                    SetAddNewState(false, true);

                    switch (mDataBindingMode)
                    {
                        case DataBindingMode.None:
                            break;
                        case DataBindingMode.Passero:
                            if (AutoWriteControls == true)
                            {
                                WriteControls();
                            }
                            break;
                        case DataBindingMode.BindingSource:
                            this.BindingSource.ResetCurrentItem();
                            break;
                        default:
                            break;
                    }
                }


                LastExecutionResult = ER;
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                //HandleExeception(ER);
            }

            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;
        }


        /// <summary>
        /// Inserts the items asynchronously.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> InsertItemsAsync(List<ModelClass> Items = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.InsertItemsAsync()";
            var ER = new ExecutionResult(ERContext);

            try
            {
                if (Items == null)
                {
                    Items = ModelItems.ToList();
                }

                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                ER = await Repository.InsertItemsAsync(Items, DbTransaction, DbCommandTimeout);
                ER.Context = ERContext;
                if (!ER.Success)
                    HandleExeception(ER);

                // Do not replace the tracked collection with the caller's subset.
                if (ER.Success)
                {
                    SyncViewModelStateFromRepository();
                    SetAddNewState(false, true);
                }
                LastExecutionResult = ER;
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                //HandleExeception(ER);
            }

            if (!ER.Success)
                HandleExeception(ER);
            return ER;
        }




        /// <summary>
        /// Inserts the item.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult InsertItem(ModelClass Item = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.InsertItem()";
            var ER = new ExecutionResult(ERContext);


            if (Item == null)
                Item = (mDataBindingMode == DataBindingMode.BindingSource &&
                        mBindingSource?.Current is ModelClass boundCurrent)
                    ? boundCurrent : ModelItem;
            if (DbTransaction == null) DbTransaction = this.DbTransaction;
            if (DbCommandTimeout == null) DbCommandTimeout = this.DbCommandTimeout;


            switch (mDataBindingMode)
            {
                case DataBindingMode.None:
                    break;
                case DataBindingMode.Passero:
                    if (AutoReadControls && ReferenceEquals(Item, ModelItem))
                        {
                            ReadControls();
                        }
                    break;
                case DataBindingMode.BindingSource:
                    //BindingSource.CurrencyManager.EndCurrentEdit()
                    BindingSource.EndEdit();
                        // Keep current selection unchanged until persistence succeeds.
                    break;
                //Item = CType(mBindingSource.Current, ModelClass)

                default:
                    break;
            }

            ER = Repository.InsertItem(Item, DbTransaction, DbCommandTimeout);
            ER.Context = ERContext;



            if (ER.Success)
            {
                SetAddNewState(false, true);
                // carica il nuovo item
                switch (mDataBindingMode)
                {
                    case DataBindingMode.None:
                        break;
                    case DataBindingMode.Passero:
                        if (AutoWriteControls == true)
                        {
                            WriteControls();
                        }
                        break;
                    case DataBindingMode.BindingSource:
                        this.BindingSource.ResetCurrentItem();
                        break;
                    default:
                        break;
                }
                SaveCompleted?.Invoke();
            }


            LastExecutionResult = ER;

            if (!ER.Success)
            {
                HandleExeception(ER);
            }

            return ER;

        }

        /// <summary>
        /// Inserts the items.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult InsertItems(List<ModelClass> Items = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContenxt = $"{mClassName}.InsertItems()";
            var ER = new ExecutionResult(ERContenxt);
            if (ModelItem == null)
            {
                ModelItem = ModelItem;
            }
            if (DbTransaction == null)
            {
                DbTransaction = this.DbTransaction;
            }

            if (DbCommandTimeout == null)
            {
                DbCommandTimeout = this.DbCommandTimeout;
            }

            ER = Repository.InsertItems(Items, DbTransaction, DbCommandTimeout);


            ER.Context = ERContenxt;
            if (ER.Success)
            {
                SyncViewModelStateFromRepository();
                SetAddNewState(false, true);
            }
            LastExecutionResult = ER;


            if (!ER.Success)
                HandleExeception(ER);

            return ER;

        }



        /// <summary>
        /// Updates the item asynchronously.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> UpdateItemAsync(ModelClass Item = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.UpdateItemAsync()";
            var ER = new ExecutionResult(ERContext);

            try
            {
                if (mAddNewState == true)
                {
                    ER = await InsertItemAsync(Item, DbTransaction, DbCommandTimeout);
                    ER.Context = ERContext;
                    LastExecutionResult = ER;
                    if (!ER.Success)
                    {
                        HandleExeception(ER);
                    }
                    return ER;
                }

                if (Item == null)
                {
                    Item = (mDataBindingMode == DataBindingMode.BindingSource &&
                            mBindingSource?.Current is ModelClass boundCurrent)
                        ? boundCurrent : ModelItem;
                }

                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                switch (mDataBindingMode)
                {
                    case DataBindingMode.None:
                        break;
                    case DataBindingMode.Passero:
                        if (AutoReadControls && ReferenceEquals(Item, ModelItem))
                        {
                            ReadControls();
                        }
                        break;
                    case DataBindingMode.BindingSource:
                        mBindingSource.EndEdit();
                        // Never adopt an unrelated selected model before UPDATE.
                        break;
                    default:
                        break;
                }

                ER = await Repository.UpdateItemAsync(Item, DbTransaction, DbCommandTimeout);

                if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();

                ER.Context = ERContext;

                LastExecutionResult = ER;
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                //HandleExeception(ER);
            }
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;
        }


        /// <summary>
        /// Updates the item ex asynchronously.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="ItemShadow">The item shadow.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> UpdateItemExAsync(ModelClass Item = null, ModelClass ItemShadow = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.UpdateItemExAsync()";
            var ER = new ExecutionResult(ERContext);

            try
            {
                if (mAddNewState == true)
                {
                    ER = await InsertItemAsync(Item, DbTransaction, DbCommandTimeout);
                    ER.Context = ERContext;
                    LastExecutionResult = ER;
                    if (!ER.Success)
                    {
                        HandleExeception(ER);
                    }
                    return ER;
                }

                if (Item == null)
                {
                    Item = (mDataBindingMode == DataBindingMode.BindingSource &&
                            mBindingSource?.Current is ModelClass boundCurrent)
                        ? boundCurrent : ModelItem;
                }
                if (ItemShadow == null && ReferenceEquals(Item, ModelItem))
                {
                    ItemShadow = ModelItemShadow;
                }

                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                switch (mDataBindingMode)
                {
                    case DataBindingMode.None:
                        break;
                    case DataBindingMode.Passero:
                        if (AutoReadControls && ReferenceEquals(Item, ModelItem))
                        {
                            ReadControls();
                        }
                        break;
                    case DataBindingMode.BindingSource:
                        mBindingSource.EndEdit();
                        // Never adopt an unrelated selected model before UPDATE.
                        break;
                    default:
                        break;
                }

                ER = await Repository.UpdateItemExAsync(Item, ItemShadow, DbTransaction, DbCommandTimeout);

                if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();

                ER.Context = ERContext;
                LastExecutionResult = ER;

            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                //HandleExeception(ER);
            }
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;
        }


        /// <summary>
        /// Updates the items asynchronously.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> UpdateItemsAsync(IList<ModelClass> Items = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.UpdateItemsAsync()";
            var ER = new ExecutionResult(ERContext);

            try
            {
                if (Items == null)
                {
                    Items = ModelItems;
                }

                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                ER = await Repository.UpdateItemsAsync(Items, DbTransaction, DbCommandTimeout);
                ER.Context = ERContext;

                LastExecutionResult = ER;

                if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();

            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;
                //HandleExeception(ER);
            }
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;
        }


        /// <summary>
        /// Updates the items ex asynchronously.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="ItemsShadow">The items shadow.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> UpdateItemsExAsync(IList<ModelClass> Items = null, IList<ModelClass> ItemsShadow = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERContext = $"{mClassName}.UpdateItemsExAsync()";
            var ER = new ExecutionResult(ERContext);

            try
            {
                if (Items == null)
                {
                    Items = ModelItems;
                }
                if (ItemsShadow == null)
                {
                    ItemsShadow = ModelItemsShadow;
                }

                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                ER = await Repository.UpdateItemsExAsync(Items, ItemsShadow, DbTransaction, DbCommandTimeout);
                ER.Context = ERContext;

                LastExecutionResult = ER;

                if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();

            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;

            }
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;
        }



        /// <summary>
        /// Updates the item.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult UpdateItem(ModelClass Item = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERcontext = $"{mClassName}.UpdateItem()";
            var ER = new ExecutionResult(ERcontext);

            if (!RaiseRequest(SaveRequest))
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ResultMessage = "Save cancelled by SaveRequest handler.";
                return ER;
            }

            if (mAddNewState == true)
            {
                ER = InsertItem(Item, DbTransaction, DbCommandTimeout);
                ER.Context = ERcontext;
                LastExecutionResult = ER;
                if (!ER.Success)
                {
                    HandleExeception(ER);
                }
                return ER;
            }


            if (Item == null)
                {
                    Item = (mDataBindingMode == DataBindingMode.BindingSource &&
                            mBindingSource?.Current is ModelClass boundCurrent)
                        ? boundCurrent : ModelItem;
                }

            if (DbTransaction == null)
            {
                DbTransaction = this.DbTransaction;
            }

            if (DbCommandTimeout == null)
            {
                DbCommandTimeout = this.DbCommandTimeout;
            }

            switch (mDataBindingMode)
            {
                case DataBindingMode.None:
                    break;
                case DataBindingMode.Passero:
                    if (AutoReadControls && ReferenceEquals(Item, ModelItem))
                        {
                            ReadControls();
                        }
                    break;
                case DataBindingMode.BindingSource:
                    mBindingSource.EndEdit();
                        // Never adopt an unrelated selected model before UPDATE.
                    break;
                default:
                    break;
            }

            ER = Repository.UpdateItem(Item, DbTransaction, DbCommandTimeout);

            if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                SyncViewModelStateFromRepository();

            ER.Context = ERcontext;

            LastExecutionResult = ER;

            if (ER.Success)
                SaveCompleted?.Invoke();

            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;

        }



        /// <summary>
        /// Updates the item ex.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="ItemShadow">The item shadow.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult UpdateItemEx(ModelClass Item = null, ModelClass ItemShadow = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ERcontext = $"{mClassName}.UpdateItemEx()";
            var ER = new ExecutionResult();


            if (mAddNewState == true)
            {
                ER = InsertItem(Item, DbTransaction, DbCommandTimeout);
                ER.Context = ERcontext;
                if (!ER.Success)
                {
                    HandleExeception(ER);
                }
                LastExecutionResult = ER;
                return ER;
            }


            if (Item == null)
                {
                    Item = (mDataBindingMode == DataBindingMode.BindingSource &&
                            mBindingSource?.Current is ModelClass boundCurrent)
                        ? boundCurrent : ModelItem;
                }
            if (ItemShadow == null && ReferenceEquals(Item, ModelItem))
            {
                ItemShadow = ModelItemShadow;
            }

            if (DbTransaction == null)
            {
                DbTransaction = this.DbTransaction;
            }

            if (DbCommandTimeout == null)
            {
                DbCommandTimeout = this.DbCommandTimeout;
            }

            switch (mDataBindingMode)
            {
                case DataBindingMode.None:
                    break;
                case DataBindingMode.Passero:
                    if (AutoReadControls && ReferenceEquals(Item, ModelItem))
                        {
                            ReadControls();
                        }
                    break;
                case DataBindingMode.BindingSource:
                    mBindingSource.EndEdit();
                        // Never adopt an unrelated selected model before UPDATE.
                    break;
                default:
                    break;
            }

            ER = Repository.UpdateItemEx(Item, ItemShadow, DbTransaction, DbCommandTimeout);

            if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                SyncViewModelStateFromRepository();


            ER.Context = ERcontext;
            LastExecutionResult = ER;
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;

        }
        /// <summary>
        /// Updates the items.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult UpdateItems(IList<ModelClass> Items = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {

            var ER = new ExecutionResult($"{mClassName}.UpdateItems()");
            string Context = ER.Context;

            if (Items == null)
            {
                Items = ModelItems;
            }

            if (DbTransaction == null)
            {
                DbTransaction = this.DbTransaction;
            }

            if (DbCommandTimeout == null)
            {
                DbCommandTimeout = this.DbCommandTimeout;
            }


            ER = Repository.UpdateItems(Items, DbTransaction, DbCommandTimeout);
            LastExecutionResult = Repository.LastExecutionResult;
            if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;

        }


        /// <summary>
        /// Updates the items ex.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="ItemsShadow">The items shadow.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult UpdateItemsEx(IList<ModelClass> Items = null, IList<ModelClass> ItemsShadow = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {

            var ER = new ExecutionResult($"{mClassName}.UpdateItemsEx()");
            string Context = ER.Context;

            if (Items == null)
            {
                Items = ModelItems;
            }
            if (ItemsShadow == null)
            {
                ItemsShadow = ModelItemsShadow;
            }


            if (DbTransaction == null)
            {
                DbTransaction = this.DbTransaction;
            }

            if (DbCommandTimeout == null)
            {
                DbCommandTimeout = this.DbCommandTimeout;
            }


            ER = Repository.UpdateItemsEx(Items, ItemsShadow, DbTransaction, DbCommandTimeout);
            LastExecutionResult = Repository.LastExecutionResult;
            if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;

        }


        /// <summary>
        /// Deletes the item.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult DeleteItem(ModelClass Item = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.DeleteItem()");
            string Context = ER.Context;

            if (!RaiseRequest(DeleteRequest))
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ResultMessage = "DeleteItem cancelled by DeleteRequest handler.";
                return ER;
            }

            if (Item == null)
            {
                Item = ModelItem;
            }
            if (DbTransaction == null)
            {
                DbTransaction = this.DbTransaction;
            }

            if (DbCommandTimeout == null)
            {
                DbCommandTimeout = this.DbCommandTimeout;
            }

            switch (mDataBindingMode)
            {
                case DataBindingMode.None:
                    ER = Repository.DeleteItem(Item, DbTransaction, DbCommandTimeout);
                    break;
                case DataBindingMode.Passero:
                    ER = Repository.DeleteItem(Item, DbTransaction, DbCommandTimeout);

                    if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    {
                        SyncViewModelStateFromRepository();
                        if (AutoWriteControls)
                            WriteControls();
                    }
                    break;
                case DataBindingMode.BindingSource:

                    // Persist before modifying the bound collection.
                    mBindingSource.EndEdit();
                    ER = Repository.DeleteItem(Item, DbTransaction, DbCommandTimeout);
                    if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    {
                        mBindingSource.DataSource = ModelItems;
                        SyncViewModelStateFromRepository();
                    }
                    break;
                default:
                    break;
            }

            ER.Context = Context;
            LastExecutionResult = ER;


            if (ER.Success)
                DeleteCompleted?.Invoke();


            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;

        }


        /// <summary>
        /// Deletes the item asynchronously.
        /// </summary>
        /// <param name="Item">The item.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> DeleteItemAsync(ModelClass Item = null, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.DeleteItemAsync()");
            string Context = ER.Context;

            try
            {
                if (Item == null)
                {
                    Item = ModelItem;
                }
                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                switch (mDataBindingMode)
                {
                    case DataBindingMode.None:
                        ER = await Repository.DeleteItemAsync(Item, DbTransaction, DbCommandTimeout);
                        break;
                    case DataBindingMode.Passero:
                        ER = await Repository.DeleteItemAsync(Item, DbTransaction, DbCommandTimeout);

                        if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                        {
                            SyncViewModelStateFromRepository();
                            if (AutoWriteControls)
                                WriteControls();
                        }
                        break;
                    case DataBindingMode.BindingSource:
                        // Persist before modifying the bound collection.
                    mBindingSource.EndEdit();
                    ER = await Repository.DeleteItemAsync(Item, DbTransaction, DbCommandTimeout);
                    if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    {
                        mBindingSource.DataSource = ModelItems;
                        SyncViewModelStateFromRepository();
                    }
                        break;
                    default:
                        break;
                }

                ER.Context = Context;
                LastExecutionResult = ER;
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;

            }
            if (!ER.Success)
            {
                HandleExeception(ER);
            }
            return ER;
        }



        /// <summary>
        /// Deletes the items .
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public ExecutionResult  DeleteItems(List<ModelClass> Items, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.DeleteItems()");
            string Context = ER.Context;

            try
            {
                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                ER = Repository.DeleteItems(Items, DbTransaction, DbCommandTimeout);

                // The repository already removes the committed rows. Never remove twice.
                if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();

                ER.Context = Context;
                LastExecutionResult = ER;
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;

            }

            if (!ER.Success)
            {
                HandleExeception(ER);
            }

            return ER;
        }


        /// <summary>
        /// Deletes the items asynchronously.
        /// </summary>
        /// <param name="Items">The items.</param>
        /// <param name="DbTransaction">The database transaction.</param>
        /// <param name="DbCommandTimeout">The database command timeout.</param>
        /// <returns></returns>
        public async System.Threading.Tasks.Task<ExecutionResult> DeleteItemsAsync(List<ModelClass> Items, IDbTransaction DbTransaction = null, int? DbCommandTimeout = null)
        {
            var ER = new ExecutionResult($"{mClassName}.DeleteItemsAsync()");
            string Context = ER.Context;

            try
            {
                if (DbTransaction == null)
                {
                    DbTransaction = this.DbTransaction;
                }

                if (DbCommandTimeout == null)
                {
                    DbCommandTimeout = this.DbCommandTimeout;
                }

                ER = await Repository.DeleteItemsAsync(Items, DbTransaction, DbCommandTimeout);

                // The repository already removes the committed rows. Never remove twice.
                if (ER.Success && Convert.ToInt32(ER.Value ?? 0) > 0)
                    SyncViewModelStateFromRepository();

                ER.Context = Context;
                LastExecutionResult = ER;
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
                ER.ErrorCode = 1;

            }

            if (!ER.Success)
            {
                HandleExeception(ER);
            }

            return ER;
        }

    }
}
