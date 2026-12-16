using Dapper;
using Microsoft.VisualBasic;
using Microsoft.VisualBasic.CompilerServices;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Wisej.Web;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="Wisej.Web.TextBox" />
    [DefaultBindingProperty("Value")]
    public partial class DbLookUpTextBox : Wisej.Web.TextBox
    {


        private Expression<Func<object, bool>> _linqExpression;
        private bool _lookupInProgress;

        private Func<object> mDynamicDataSource;

        [Browsable(false)]
        public Func<object> DynamicDataSource
        {
            get { return mDynamicDataSource; }
            set 
            { 
                if (!ReferenceEquals(mDynamicDataSource, value))
                {
                    mDynamicDataSource = value;
                    InvalidateSourceResult();
                }
            }
        }

        private object mDataSource;

        
        public object DataSource
        {
            get { return mDataSource; }
            set
            {
                if (!ReferenceEquals(mDataSource, value))
                {
                    mDataSource = value;
                    InvalidateSourceResult();
                }
                // The lookup enumerates the source once when requested; an
                // unused DataTable conversion here could enumerate or fail early.

            }
        }


        public void SetFilter(Expression<Func<object, bool>> linqExpression)
        {
            if (!ReferenceEquals(_linqExpression, linqExpression))
            {
                _linqExpression = linqExpression;
                InvalidateSourceResult();
            }
        }

        public  void ClearFilter()
        {
            SetFilter(null);
        }






        /// <summary>
        /// Gets or sets the data bind controls.
        /// </summary>
        /// <value>
        /// The data bind controls.
        /// </value>
        public Dictionary<string, DataBindControl> DataBindControls { get; set; } = new Dictionary<string, DataBindControl>(StringComparer.InvariantCultureIgnoreCase);

        /// <summary>
        /// The parameters
        /// </summary>
        private DynamicParameters parameters = new DynamicParameters();

        /// <summary>
        /// Occurs when [e look up].
        /// </summary>
        public event eLookUpDataEventHandler eLookUp;
        /// <summary>
        /// 
        /// </summary>
        public delegate void eLookUpDataEventHandler();

        #region Initialization
        // Initialization Code 
        /// <summary>
        /// Initializes a new instance of the <see cref="DbLookUpTextBox"/> class.
        /// </summary>
        public DbLookUpTextBox()
        {
            InitializeComponent();
            SetControl();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DbLookUpTextBox"/> class.
        /// </summary>
        /// <param name="ModelClass">The model class.</param>
        public DbLookUpTextBox(Type ModelClass = null)
        {
            InitializeComponent();
            SetControl();

        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DbLookUpTextBox"/> class.
        /// </summary>
        /// <param name="container">The container.</param>
        public DbLookUpTextBox(IContainer container)
        {
            container.Add(this);
            InitializeComponent();
            SetControl();
        }

        /// <summary>
        /// Sets the control.
        /// </summary>
        private void SetControl()
        {
            //TextChanged += DbLookUpTextBox_TextChanged;
            KeyPress += DbLookUpTextBox_KeyPress;
            foreach (Binding item in DataBindings)
            {
                if (item.PropertyName == "Value")
                    item.DataSourceUpdateMode = DataSourceUpdateMode.OnPropertyChanged;
            }
        }
        /// <summary>
        /// Handles the TextChanged event of the DbLookUpTextBox control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void DbLookUpTextBox_TextChanged(object sender, EventArgs e)
        {
            //e.Handled = true;
            return;
            //{
            //    if (Lock == false)
            //    {
            //        this.LookUp(true);
            //    }
            //}
        }

        /// <summary>
        /// Handles the KeyPress event of the DbLookUpTextBox control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="KeyPressEventArgs"/> instance containing the event data.</param>
        private void DbLookUpTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {

            if (mLookUpOnEdit)
            {
                Lock = true;
                this.LookUp(true);
                e.Handled = true;
                Lock = false;
            }
            else
            {
                this.ClearControls(true);
                if (e.KeyChar == (char)Keys.Tab | e.KeyChar == (char)Keys.Enter)
                {
                    Lock = true;
                    this.LookUp(true);
                    //e.Handled = true;
                    Lock = false;
                }

            }

        }

        #endregion

        /// <summary>
        /// 
        /// </summary>
        public enum LookUpModes
        {
            /// <summary>
            /// The standard
            /// </summary>
            Standard = 0,
            /// <summary>
            /// The enhanced
            /// </summary>
            Enhanced = 1
        }

        /// <summary>
        /// Gets the name of the edit property.
        /// </summary>
        /// <value>
        /// The name of the edit property.
        /// </value>
        public string EditPropertyName { get; private set; } = "Value";
        /// <summary>
        /// The m look up mode
        /// </summary>
        private LookUpModes mLookUpMode = LookUpModes.Standard;
        /// <summary>
        /// Gets or sets the look up mode.
        /// </summary>
        /// <value>
        /// The look up mode.
        /// </value>
        public LookUpModes LookUpMode
        {
            get
            {
                return mLookUpMode;
            }
            set
            {
                mLookUpMode = value;
            }
        }
        /// <summary>
        /// The lock
        /// </summary>
        private bool Lock = false;
#pragma warning disable CS0414 // Il campo 'DbLookUpTextBox.SameColumn' è assegnato, ma il suo valore non viene mai usato
        /// <summary>
        /// The same column
        /// </summary>
        private bool SameColumn = false;
#pragma warning restore CS0414 // Il campo 'DbLookUpTextBox.SameColumn' è assegnato, ma il suo valore non viene mai usato
        /// <summary>
        /// The valid look up
        /// </summary>
        public bool ValidLookUp = false;

     
        /// <summary>
        /// The m show search tool
        /// </summary>
        private bool mShowSearchTool = true;

        /// <summary>
        /// Gets or sets a value indicating whether [show search tool].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [show search tool]; otherwise, <c>false</c>.
        /// </value>
        public bool ShowSearchTool
        {
            get
            {
                return mShowSearchTool;
            }
            set
            {
                mShowSearchTool = value;
                Tools["search"].Visible = value;
            }
        }
        /// <summary>
        /// The m show clear tool
        /// </summary>
        private bool mShowClearTool = false;
        /// <summary>
        /// Gets or sets a value indicating whether [show clear tool].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [show clear tool]; otherwise, <c>false</c>.
        /// </value>
        public bool ShowClearTool
        {
            get
            {
                return mShowClearTool;
            }
            set
            {
                mShowClearTool = value;
                Tools["clear"].Visible = value;
            }
        }

        /// <summary>
        /// The m look up on edit
        /// </summary>
        private bool mLookUpOnEdit = false;
        /// <summary>
        /// Gets or sets a value indicating whether [look up on edit].
        /// </summary>
        /// <value>
        ///   <c>true</c> if [look up on edit]; otherwise, <c>false</c>.
        /// </value>
        public bool LookUpOnEdit
        {
            get
            {
                return mLookUpOnEdit;
            }
            set
            {
                mLookUpOnEdit = value;
            }
        }

        /// <summary>
        /// The m value member
        /// </summary>
        private string mValueMember = "";
        /// <summary>
        /// Gets or sets the value member.
        /// </summary>
        /// <value>
        /// The value member.
        /// </value>
        public string ValueMember
        {
            get
            {
                string ValueMemberRet = default;
                ValueMemberRet = mValueMember;
                return ValueMemberRet;
            }
            set
            {
                mValueMember = value;
                if (mValueMember.Equals(mDisplayMember, StringComparison.InvariantCultureIgnoreCase))
                {
                    LookUpMode = LookUpModes.Standard;
                    SameColumn = true;
                }
                else
                {
                    LookUpMode = LookUpModes.Enhanced;
                    SameColumn = false;
                }
                SetupDefault();
            }
        }
        /// <summary>
        /// The m display member
        /// </summary>
        private string mDisplayMember = "";
        /// <summary>
        /// Gets or sets the display member.
        /// </summary>
        /// <value>
        /// The display member.
        /// </value>
        public string DisplayMember
        {
            get
            {
                string DisplayMemberRet = default;
                DisplayMemberRet = mDisplayMember;
                return DisplayMemberRet;
            }
            set
            {
                mDisplayMember = value;
                if (mValueMember.Equals(mDisplayMember, StringComparison.InvariantCultureIgnoreCase))
                {
                    LookUpMode = LookUpModes.Standard;
                    SameColumn = true;
                }
                else
                {
                    LookUpMode = LookUpModes.Enhanced;
                    SameColumn = false;
                }
                SetupDefault();
            }
        }
        /// <summary>
        /// The m value
        /// </summary>
        private object mValue = null;

        /// <summary>
        /// Gets or sets the value.
        /// </summary>
        /// <value>
        /// The value.
        /// </value>
        [Bindable(true)]
        public object Value
        {
            get
            {
                object ValueRet = default;
                ValueRet = mValue;
                return ValueRet;
            }
            set
            {

                if (this.DisplayMember.Trim() == "" | this.ValueMember.Trim() == "")
                    return;

                if (_lookupInProgress)
                    return;

                if (value == null | value == System.DBNull.Value)
                {
                    ClearControls();
                    this.Text = "";
                    return;
                }

                if (ValidLookUp && value != null && value.Equals(mValue))
                    return;

                if (ValidLookUp && mValue == value)
                    return;

                // The assigned key must not be confused with the previous
                // display text when resolving an enhanced lookup.
                if (SameColumn)
                    Text = value.ToString();
                LookUpCore(false, value);

            }
        }

        /// <summary>
        /// Gets or sets the database connection.
        /// </summary>
        /// <value>
        /// The database connection.
        /// </value>
        public IDbConnection DbConnection { get; set; }
        /// <summary>
        /// Gets the SQL query.
        /// </summary>
        /// <value>
        /// The SQL query.
        /// </value>
        public string SQLQuery { get; private set; }
        /// <summary>
        /// Gets or sets the database parameters.
        /// </summary>
        /// <value>
        /// The database parameters.
        /// </value>
        public DynamicParameters DbParameters { get; set; } = new DynamicParameters();
        /// <summary>
        /// Gets the model.
        /// </summary>
        /// <value>
        /// The model.
        /// </value>
        public IDictionary<string, object> Model { get; private set; } = null;
        /// <summary>
        /// The table name
        /// </summary>
        private string TableName = "";
        /// <summary>
        /// The m model class
        /// </summary>
        private Type mModelClass;
        /// <summary>
        /// Gets or sets the model class.
        /// </summary>
        /// <value>
        /// The model class.
        /// </value>
        public Type ModelClass
        {
            get
            { return mModelClass; }
            set
            {
                mModelClass = value;
                TableName = Passero.Framework. Utilities.GetModelTableName(mModelClass);
            }
        }

        public Type ModelType
        {
            get
            { return mModelClass; }
            set
            {
                mModelClass = value;
                TableName = Passero.Framework.Utilities.GetModelTableName(mModelClass);
                
            }
        }

        /// <summary>
        /// Gets or sets the select clause.
        /// </summary>
        /// <value>
        /// The select clause.
        /// </value>
        public string SelectClause { get; set; } = " * ";
        /// <summary>
        /// Gets or sets the where clause.
        /// </summary>
        /// <value>
        /// The where clause.
        /// </value>
        public string WhereClause { get; set; } = "";
        /// <summary>
        /// Setups the default.
        /// </summary>
        public void SetupDefault()
        {


        }

        /// <summary>
        /// Clears the controls.
        /// </summary>
        /// <param name="FromEditing">if set to <c>true</c> [from editing].</param>
        public void ClearControls(bool FromEditing = false)
        {
            ResetLookupState();
            ClearBoundControls();
        }

        private void InvalidateSourceResult()
        {
            // Configuration changes do not perform a query, but a row
            // resolved by a different source/filter is no longer valid.
            if (!_lookupInProgress && (ValidLookUp || Model != null))
            {
                ResetLookupState();
                ClearBoundControls();
            }
        }

        private void ResetLookupState()
        {
            ValidLookUp = false;
            Model = null;
            mValue = null;
        }

        private bool ClearBoundControls()
        {
            bool success = true;
            // Bindings can be altered by control property events. Enumerate a
            // snapshot and release every temporary control, even on failure.
            foreach (DataBindControl item in (DataBindControls?.Values.ToArray() ?? Array.Empty<DataBindControl>()))
            {
                try
                {
                    using (var control = (Control)Activator.CreateInstance(item.Control.GetType()))
                    {
                        object value = Interaction.CallByName(control, item.ControlPropertyName, CallType.Get);
                        Interaction.CallByName(item.Control, item.ControlPropertyName, CallType.Set, value);
                    }
                }
                catch (Exception ex)
                {
                    success = false;
                    TraceLookupFailure(ex);
                }
            }
            return success;
        }

        private static void TraceLookupFailure(Exception ex)
        {
            // Diagnostics must not expose lookup values, SQL or connection data.
            System.Diagnostics.Trace.TraceWarning("DbLookUpTextBox operation failed: " + ex.GetType().Name);
        }
        /// <summary>
        /// Ensures the SQL query value member.
        /// </summary>
        private void EnsureSQLQueryValueMember()
        {
            this.SQLQuery = "";
            this.parameters = new DynamicParameters();

            if (this.ModelClass == null)
                return;

            //if (this.Text == "")
            //    return;

            string TableName = Passero.Framework.Utilities.GetModelTableName(this.ModelClass);
            this.SQLQuery = $"SELECT {this.SelectClause} FROM {TableName} WHERE {this.ValueMember}=@ValueMember";


            if (String.IsNullOrEmpty(WhereClause) == false)
            {
                this.SQLQuery = this.SQLQuery + $" AND {WhereClause}";
            }

            // Preserve caller-supplied filter values and Dapper parameter metadata.
            // The lookup input (@ValueMember/@DisplayMember) is added below,
            // so its current value retains precedence over a duplicate name.
            parameters.AddDynamicParams(this.DbParameters);
            //parameters.Add("@ValueMember", this.mValue);
            parameters.Add("@ValueMember", this.Text);

        }


        /// <summary>
        /// Ensures the SQL query display member.
        /// </summary>
        private void EnsureSQLQueryDisplayMember()
        {
            this.SQLQuery = "";
            parameters = new DynamicParameters();
            if (this.ModelClass == null)
                return;

           

            string TableName = Passero.Framework.Utilities.GetModelTableName(this.ModelClass);
            this.SQLQuery = $"SELECT {this.SelectClause} FROM {TableName} WHERE {this.DisplayMember}=@DisplayMember";

            if (String.IsNullOrEmpty(WhereClause) == false)
            {
                this.SQLQuery = this.SQLQuery + $" AND {WhereClause}";
            }

            // Preserve caller-supplied filter values and Dapper parameter metadata.
            // The lookup input (@ValueMember/@DisplayMember) is added below,
            // so its current value retains precedence over a duplicate name.
            parameters.AddDynamicParams(this.DbParameters);


            parameters.Add("@DisplayMember", this.Text);

        }


        private void EnsureDynamicDataSource(object lookupInput)
        {
            Model = ResolveDataSource(DynamicDataSource.Invoke(), lookupInput, allowSingleItem: true);
        }

        private void EnsureDataSource(object lookupInput)
        {
            Model = ResolveDataSource(DataSource, lookupInput, allowSingleItem: false);
        }

        private IDictionary<string, object> ResolveDataSource(object source, object lookupInput, bool allowSingleItem)
        {
            if (source == null)
                return null;

            // ExecutionResult<T>.Value is a PROPERTY, not a field. Never use
            // data carried by a failed result, even if it contains old rows.
            if (source is ExecutionResult result)
            {
                if (result.Failed)
                    throw new InvalidOperationException("The lookup data source reported a failure.");
                source = result.Value;
            }
            else
            {
                var type = source.GetType();
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ExecutionResult<>))
                {
                    var code = (ExecutionResultCodes)type.GetProperty("ResultCode").GetValue(source);
                    if (code == ExecutionResultCodes.Failed)
                        throw new InvalidOperationException("The lookup data source reported a failure.");
                    source = type.GetProperty("Value").GetValue(source);
                    // The generated predicate belongs only to this result.
                    // Never replace a caller's explicit SetFilter predicate.
                    if (source is IList list && source.GetType().IsGenericType &&
                        source.GetType().GetGenericTypeDefinition() == typeof(List<>))
                    {
                        ModelClass = Passero.Framework.ReflectionHelper.GetListType(list);
                        var predicate = _linqExpression ??
                            Passero.Framework.LinqHelper.BuildDynamicLinqQuery(ValueMember, lookupInput, ModelClass);
                        return ToLookupModel(list.Cast<object>().FirstOrDefault(predicate.Compile()));
                    }
                }
            }

            if (source == null)
                return null;

            if (source is IDictionary<string, object> dictionary)
                return allowSingleItem ? dictionary : null;

            if (source is IEnumerable enumerable && !(source is string))
            {
                var items = enumerable.Cast<object>();
                var item = _linqExpression == null
                    ? items.FirstOrDefault()
                    : items.FirstOrDefault(_linqExpression.Compile());
                return ToLookupModel(item);
            }

            return allowSingleItem ? ToLookupModel(source) : null;
        }

        private static IDictionary<string, object> ToLookupModel(object item)
        {
            if (item == null) return null;
            if (item is IDictionary<string, object> dictionary) return dictionary;
            return item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                .ToDictionary(p => p.Name, p => p.GetValue(item));
        }

        /// <summary>
        /// Looks up.
        /// </summary>
        /// <param name="FromEditing">if set to <c>true</c> [from editing].</param>
        /// <returns></returns>
        public bool LookUp(bool FromEditing = false)
        {
            return LookUpCore(FromEditing, Text);
        }

        private bool LookUpCore(bool FromEditing, object lookupInput)
        {
            // A binding event can run during Text or control updates.
            // Avoid re-entering the same lookup while its state is incomplete.
            if (_lookupInProgress)
                return false;
            _lookupInProgress = true;
            bool previousLock = Lock;
            try
            {
                ResetLookupState();
                SQLQuery = "";
                parameters = new DynamicParameters();

                if (ClearBoundControls())
                {
                    if (DynamicDataSource != null)
                        EnsureDynamicDataSource(lookupInput);
                    else if (DataSource != null)
                        EnsureDataSource(lookupInput);
                    else if (SameColumn)
                        EnsureSQLQueryValueMember();
                    else
                        EnsureSQLQueryDisplayMember();

                    if (Model != null)
                    {
                        if (!Model.TryGetValue(ValueMember, out var key) || key == null || key == DBNull.Value ||
                            !Model.TryGetValue(SameColumn ? ValueMember : DisplayMember, out var display) ||
                            display == null || display == DBNull.Value)
                            throw new InvalidOperationException("The lookup result lacks its key or display value.");

                        Lock = true;
                        Text = display.ToString();
                        mValue = key;
                        Lock = previousLock;

                        foreach (var item in (DataBindControls?.Values.ToArray() ?? Array.Empty<DataBindControl>()))
                        {
                            if (!Model.TryGetValue(item.ModelPropertyName, out var value))
                                throw new InvalidOperationException("The lookup result lacks a bound property.");
                            Interaction.CallByName(item.Control, item.ControlPropertyName, CallType.Set,
                                value == null || value == DBNull.Value ? "" : value);
                        }

                        ValidLookUp = true;
                    }
                }
            }
            catch (Exception ex)
            {
                TraceLookupFailure(ex);
                // Some controls may already have received the new row. Clear
                // them all again; a failure is never reported as a valid row.
                ResetLookupState();
                ClearBoundControls();
            }
            finally
            {
                try
                {
                    if (!ValidLookUp)
                    {
                        ResetLookupState();
                        Lock = true;
                        Text = "";
                    }
                }
                finally
                {
                    Lock = previousLock;
                    _lookupInProgress = false;
                }
            }

            // Existing notification contract: once after a completed attempt,
            // including no match/failure. Subscriber exceptions are not hidden.
            eLookUp?.Invoke();
            return ValidLookUp;
        }
        /// <summary>
        /// Gets the bound control key.
        /// </summary>
        /// <param name="Control">The control.</param>
        /// <param name="PropertyName">Name of the property.</param>
        /// <returns></returns>
        private string GetBoundControlKey(Control Control, string PropertyName)
        {
            string objname = Conversions.ToString(Interaction.CallByName(Control, "Name", CallType.Get, (object[])null));
            return (objname + "|" + PropertyName.Trim()).ToLower();
        }
        /// <summary>
        /// Adds the control.
        /// </summary>
        /// <param name="Control">The control.</param>
        /// <param name="ControlPropertyName">Name of the control property.</param>
        /// <param name="ModelPropertyName">Name of the model property.</param>
        /// <returns></returns>
        public bool AddControl(Control Control, string ControlPropertyName, string ModelPropertyName)
        {
            string Key = GetBoundControlKey(Control, ControlPropertyName);

            var _DataBindControl = new DataBindControl();
            _DataBindControl.Control = Control;
            _DataBindControl.ControlPropertyName = ControlPropertyName;
            _DataBindControl.ModelPropertyName = ModelPropertyName;

            DataBindControls[Key] = _DataBindControl;
            return true;
        }

        /// <summary>
        /// Removes the control.
        /// </summary>
        /// <param name="Control">The control.</param>
        /// <param name="ControlPropertyName">Name of the control property.</param>
        /// <returns></returns>
        public int RemoveControl(Control Control, string ControlPropertyName)
        {
            string Key = GetBoundControlKey(Control, ControlPropertyName);
            return RemoveControl(Key);
        }

        /// <summary>
        /// Removes the control.
        /// </summary>
        /// <param name="Key">The key.</param>
        /// <returns></returns>
        public int RemoveControl(string Key)
        {
            if (DataBindControls.ContainsKey(Key) == true)
            {
                DataBindControls.Remove(Key);
                return 1;
            }
            else
            {
                return 0;
            }
        }

        /// <summary>
        /// Removes the control.
        /// </summary>
        /// <param name="Control">The control.</param>
        /// <returns></returns>
        public int RemoveControl(Control Control)
        {
            string objname = Conversions.ToString(Interaction.CallByName(Control, "Name", CallType.Get, (object[])null));
            string keytofind = (objname + "|").ToLower();
            return _RemoveControl(keytofind);
        }

        /// <summary>
        /// Removes the control.
        /// </summary>
        /// <param name="keytofind">The keytofind.</param>
        /// <returns></returns>
        private int _RemoveControl(string keytofind)
        {
            int removedobjects = 0;
            List<string> keys;
            keys = DataBindControls.Keys.Where(key => key.StartsWith(keytofind)).ToList();
            if (keys.Count > 0)
            {

                foreach (string key in keys)
                {
                    DataBindControls.Remove(key);
                    removedobjects += 1;
                }
            }

            return removedobjects;
        }

    }
}
