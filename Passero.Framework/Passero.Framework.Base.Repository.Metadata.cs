using Dapper;
using Dapper.Contrib.Extensions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
//using Passero.Framework.Base;
#nullable enable

namespace Passero.Framework
{
    public partial class Repository<ModelClass>
        where ModelClass : class
    {
        public string DefaultSQLQuery { get; set; } = "";
        /// <summary>
        /// The m default SQL query parameters
        /// </summary>
        private DynamicParameters mDefaultSQLQueryParameters;
        /// <summary>
        /// Gets or sets the default SQL query parameters.
        /// </summary>
        /// <value>
        /// The default SQL query parameters.
        /// </value>
        public DynamicParameters DefaultSQLQueryParameters
        {
            get
            {
                return mDefaultSQLQueryParameters;
            }
            set
            {
                mDefaultSQLQueryParameters = value;
            }
        }



        private static readonly ConcurrentDictionary<Type, string> _tableNameCache = new();
        /// <summary>
        /// Gets the name of the table.
        /// </summary>
        /// <returns></returns>
        /// 
        public string GetTableName()
        {
            return _tableNameCache.GetOrAdd(typeof(ModelClass), type =>
            {
                var tableAttr = type.GetCustomAttribute<TableAttribute>();
                return tableAttr?.Name ?? type.Name;
            });
        }
        public string GetTableNameNoCache()
        {
            string tableName = "";
            var type = typeof(ModelClass);
            var tableAttr = type.GetCustomAttribute<Dapper.Contrib.Extensions.TableAttribute>();

            if (tableAttr is not null)
            {
                tableName = tableAttr.Name;
                return tableName;
            }

            return type.Name; // & "s"
        }

        /// <summary>
        /// Sets the name of the table.
        /// </summary>
        /// <param name="TableName">Name of the table.</param>
        /// <returns></returns>
        public bool SetTableName(string TableName)
        {


            var type = typeof(ModelClass);
            var tableAttr = type.GetCustomAttribute<System.ComponentModel.DataAnnotations.Schema.TableAttribute>();

            var n = new System.ComponentModel.DataAnnotations.Schema.TableAttribute(TableName);
            n = tableAttr;

            Utilities.Assign(ref tableAttr, n);
            return default;

        }

        /// <summary>
        /// Gets the name of the key column.
        /// </summary>
        /// <returns></returns>
        /// <summary>
        /// Elenco delle proprietà che costituiscono la chiave primaria.
        /// Le chiavi composte sono rappresentate per intero.
        /// </summary>
        public string[] GetKeyPropertyNames()
            => Utilities.GetModelPrimaryKeysPropertiesInfo(typeof(ModelClass))
                .Select(p => p.Name).ToArray();

        /// <summary>
        /// Nomi fisici delle colonne che costituiscono la chiave primaria.
        /// </summary>
        public string[] GetKeyColumnNames()
            => Utilities.GetModelPrimaryKeysPropertiesInfo(typeof(ModelClass))
                .Select(Utilities.GetMappedColumnName).ToArray();

        /// <summary>
        /// API storica per modelli a chiave singola: una chiave composta
        /// deve essere gestita esplicitamente con GetKeyColumnNames().
        /// </summary>
        public string? GetKeyColumnName()
        {
            var names = GetKeyColumnNames();
            if (names.Length > 1)
                throw new InvalidOperationException("Il modello ha una chiave composta. Usare GetKeyColumnNames().");
            return names.FirstOrDefault();
        }

        /// <summary>
        /// Restituisce le colonne fisiche delle proprietà, opzionalmente escluse le chiavi.
        /// </summary>
        public string GetColumns(bool excludeKey = false)
            => string.Join(", ", GetProperties(excludeKey).Select(Utilities.GetMappedColumnName));

        /// <summary>
        /// Segnaposto SQL dei parametri corrispondenti alle proprietà selezionate.
        /// </summary>
        public string GetPropertyNames(bool excludeKey = false)
            => string.Join(", ", GetProperties(excludeKey).Select(p => $"@{p.Name}"));

        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new ConcurrentDictionary<Type, PropertyInfo[]>();

        public IEnumerable<PropertyInfo> GetProperties(bool excludeKey = false)
        {
            var properties = _propertyCache.GetOrAdd(typeof(ModelClass), type => type.GetProperties());
            return excludeKey ? properties.Where(p => !Utilities.IsModelPrimaryKey(p)) : properties;
        }

        /// <summary>
        /// API storica per modelli a chiave singola; impedisce la selezione
        /// silenziosa della prima parte di una chiave composta.
        /// </summary>
        public string? GetKeyPropertyName()
        {
            var names = GetKeyPropertyNames();
            if (names.Length > 1)
                throw new InvalidOperationException("Il modello ha una chiave composta. Usare GetKeyPropertyNames().");
            return names.FirstOrDefault();
        }

        private void ValidateConnection(bool OpenIfNotOpen = false)
        {
            if (DbConnection == null)
                throw new InvalidOperationException($"{mClassName}: Database connection not initialized");
            if (OpenIfNotOpen && DbConnection.State != ConnectionState.Open)
            {
                DbConnection.Open();
                if (DbConnection.State != ConnectionState.Open)
                    throw new InvalidOperationException($"{mClassName}: Database connection is not open");
            }
        }

        private void UpdateViewModelAndShadow()
        {
            if (ViewModel != null)
            {
                ViewModel.ModelItem = _ModelItem;
            }
            SetModelItemShadow();
            LastExecutionResult = new ExecutionResult(mClassName);
        }

        private void SetQueryParameters(string query, object parameters)
        {
            mSQLQuery = query;
            Parameters = Utilities.GetDynamicParameters(parameters);
        }

        private void HandleGetItemError(ExecutionResult<ModelClass> er, Exception ex, string query)
        {
            er.ResultCode = ExecutionResultCodes.Failed;
            er.Exception = ex;
            er.ResultMessage = ex.Message;
            er.ErrorCode = 1;
            er.DebugInfo = $"SQLQuery = {query}";
            LastExecutionResult = er.ToExecutionResult();
            HandleException(er.ToExecutionResult());
        }

    }
}
