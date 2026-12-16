using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;


namespace Passero.Framework.Base
{
    public enum DatabaseProvider
    {
        SqlServer,
        MySql,
        PostgreSql,
        Oracle,
        Sqlite
    }

    public enum EntityState
    {
        Added,
        Modified,
        Deleted
    }
    /// <summary>
    /// 
    /// </summary>
    public class DbContext : IDisposable
    {
        private readonly ConcurrentDictionary<object, EntityState> _changeTracker = new();
        private readonly Dictionary<Type, object> _dbSets = new();

        private const string mClassName = "Passero.Framework.DbContext";

        private IDbConnection mDbConnection { get; set; }
        private IDbTransaction mDbTransaction { get; set; }
        private bool _ownsConnection;
        private bool _ownsTransaction;
        private bool _disposed;

        /// <summary>True only when the context created the active connection via Init.</summary>
        public bool OwnsDbConnection => _ownsConnection;

        /// <summary>True only when BeginTransaction created the active transaction.</summary>
        public bool OwnsDbTransaction => _ownsTransaction;

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DbContext));
        }

        private static void ReleaseOwnedConnection(IDbConnection connection)
        {
            try { connection.Close(); }
            finally { connection.Dispose(); }
        }

        // New connections must reach registered repositories before the context
        // publishes them. A failed binding must not detach the previous connection.
        private void AssignConnection(IDbConnection connection, bool ownsConnection)
        {
            ThrowIfDisposed();
            if (ReferenceEquals(mDbConnection, connection))
                return;
            if (mDbTransaction != null)
                throw new InvalidOperationException(
                    "Impossibile sostituire la connessione durante una transazione attiva.");

            var previous = mDbConnection;
            var previousOwned = _ownsConnection;
            var updated = new List<IPasseroRepository<ModelBase>>();
            try
            {
                foreach (var viewModel in ViewModels.Values)
                {
                    var repository = viewModel?.Repository;
                    if (repository == null)
                        continue;
                    repository.DbConnection = connection;
                    updated.Add(repository);
                }
            }
            catch
            {
                foreach (var repository in updated)
                {
                    try { repository.DbConnection = previous; }
                    catch { /* Preserve the original binding exception. */ }
                }
                throw;
            }

            mDbConnection = connection;
            _ownsConnection = ownsConnection;

            // A caller-supplied connection is borrowed and must remain untouched.
            if (previousOwned && previous != null)
                ReleaseOwnedConnection(previous);
        }

        private void AssignTransaction(IDbTransaction transaction, bool ownsTransaction)
        {
            ThrowIfDisposed();
            if (ReferenceEquals(mDbTransaction, transaction))
                return;
            var previous = mDbTransaction;
            var updated = new List<IPasseroRepository<ModelBase>>();
            try
            {
                foreach (var viewModel in ViewModels.Values)
                {
                    var repository = viewModel?.Repository;
                    if (repository == null)
                        continue;
                    repository.DbTransaction = transaction;
                    updated.Add(repository);
                }
            }
            catch
            {
                foreach (var repository in updated)
                {
                    try { repository.DbTransaction = previous; }
                    catch { /* Preserve the original binding exception. */ }
                }
                throw;
            }
            mDbTransaction = transaction;
            _ownsTransaction = ownsTransaction;
        }

        public Dictionary<string, ViewModel<ModelBase>> ViewModels { get; set; } = new Dictionary<string, ViewModel<ModelBase>>();
        public string ConnectionString { get; set; }

        /// <summary>
        /// Gets or sets the database provider.
        /// </summary>
        /// <value>
        /// The database provider.
        /// </value>
        public DatabaseProvider Provider { get; set; } = DatabaseProvider.SqlServer;

        protected virtual void OnConfiguring()
        {

            ConnectionString = "DefaultConnectionString";
        }

        public void SetConnectionString(string connectionString)
        {
            ConnectionString = connectionString;
        }

        public DbContext()
        {
            OnConfiguring();
        }
        public DbContext(DbContextOptionsBuilder optionsBuilder)
        {
            ConnectionString = optionsBuilder.GetConnectionString();
        }

        protected virtual void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseConnectionString("DefaultConnectionString");
        }

        public ExecutionResult Init(string ConnectionString = "")
        {
            var ER = new ExecutionResult($"{mClassName}.Init()");
            IDbConnection candidate = null;
            try
            {
                ThrowIfDisposed();
                if (mDbTransaction != null)
                    throw new InvalidOperationException(
                        "Impossibile reinizializzare la connessione durante una transazione attiva.");

                var effectiveConnectionString = string.IsNullOrWhiteSpace(ConnectionString)
                    ? this.ConnectionString : ConnectionString;
                if (string.IsNullOrWhiteSpace(effectiveConnectionString))
                    throw new ArgumentException("ConnectionString vuota.");

                candidate = CreateDbConnection(effectiveConnectionString);
                candidate.Open();

                // Init creates and owns its connection. An existing borrowed
                // connection is replaced but never closed or disposed.
                var installed = candidate;
                try
                {
                    AssignConnection(installed, ownsConnection: true);
                }
                finally
                {
                    if (ReferenceEquals(mDbConnection, installed))
                        candidate = null;
                }
                this.ConnectionString = effectiveConnectionString;
            }
            catch (Exception ex)
            {
                candidate?.Dispose();
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ErrorCode = 1;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
            }
            return ER;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            var transaction = mDbTransaction;
            var ownsTransaction = _ownsTransaction;
            mDbTransaction = null;
            _ownsTransaction = false;
            foreach (var viewModel in ViewModels.Values)
            {
                try
                {
                    if (viewModel?.Repository != null)
                        viewModel.Repository.DbTransaction = null;
                }
                catch { /* Continue releasing owned resources during shutdown. */ }
            }

            try
            {
                if (ownsTransaction && transaction != null)
                {
                    try { transaction.Rollback(); }
                    catch { /* Best effort; transaction handles must still be released. */ }
                    finally { transaction.Dispose(); }
                }
            }
            finally
            {
                var connection = mDbConnection;
                var ownsConnection = _ownsConnection;
                mDbConnection = null;
                _ownsConnection = false;
                foreach (var viewModel in ViewModels.Values)
                {
                    try
                    {
                        if (viewModel?.Repository != null)
                            viewModel.Repository.DbConnection = null;
                    }
                    catch { /* Continue releasing owned resources during shutdown. */ }
                }
                if (ownsConnection && connection != null)
                    ReleaseOwnedConnection(connection);
            }
        }

        public DbSet<T> Set<T>() where T : class
        {
            if (!_dbSets.ContainsKey(typeof(T)))
            {
                _dbSets[typeof(T)] = new DbSet<T>();
            }

            return (DbSet<T>)_dbSets[typeof(T)];
        }

        /// <summary>
        /// Caller-assigned connections are borrowed. Init() creates owned connections.
        /// Replacing an active connection is forbidden while a transaction is attached.
        /// </summary>
        public IDbConnection DbConnection
        {
            get => mDbConnection;
            set => AssignConnection(value, ownsConnection: false);
        }

        /// <summary>
        /// Caller-assigned transactions remain caller-owned; only transactions
        /// created by BeginTransaction may be committed or rolled back here.
        /// </summary>
        public IDbTransaction DbTransaction
        {
            get => mDbTransaction;
            set
            {
                ThrowIfDisposed();
                if (_ownsTransaction && mDbTransaction != null &&
                    !ReferenceEquals(mDbTransaction, value))
                    throw new InvalidOperationException(
                        "Impossibile sostituire una transazione gestita dal contesto.");
                AssignTransaction(value, ownsTransaction: false);
            }
        }

        public ExecutionResult Ping(string ConnectionString = "")
        {
            var ER = new ExecutionResult($"{mClassName}.Ping()");

            if (string.IsNullOrWhiteSpace(ConnectionString))
            {
                ConnectionString = this.ConnectionString;
            }

            if (string.IsNullOrEmpty(ConnectionString))
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ResultMessage = "Empty ConnectionString!";
                ER.ErrorCode = 1;
                return ER;
            }

            try
            {
                ThrowIfDisposed();
                using (var dbConnection = CreateDbConnection(ConnectionString))
                {
                    dbConnection.Open();
                }
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ErrorCode = 2;
                ER.Exception = ex;
                ER.ResultMessage = ex.Message;
            }

            return ER;
        }

        public bool AddViewModel(ViewModel<ModelBase> ViewModel)
        {
            if (!ViewModels.ContainsKey(ViewModel.Name))
            {
                ViewModels.Add(ViewModel.Name, ViewModel);
                ViewModel.Repository.DbConnection = DbConnection;
                ViewModel.Repository.DbTransaction = DbTransaction;
                return true;
            }
            else
            {
                return false;
            }
        }

        public bool RemoveViewModel(ViewModel<ModelBase> ViewModel)
        {
            if (ViewModels.ContainsKey(ViewModel.Name))
            {
                ViewModels.Remove(ViewModel.Name);
                return true;
            }
            else
            {
                return false;
            }
        }

        public ExecutionResult BeginTransaction(IsolationLevel IsolationLevel = IsolationLevel.ReadCommitted, string TransactionName = "")
        {
            var ER = new ExecutionResult($"{mClassName}.BeginTransaction()");
            try
            {
                ThrowIfDisposed();
                if (mDbTransaction != null)
                    throw new InvalidOperationException("Una transazione è già attiva.");
                if (mDbConnection == null)
                    throw new InvalidOperationException("La connessione non è stata inizializzata.");
                if (mDbConnection.State != ConnectionState.Open)
                    mDbConnection.Open();

                var created = mDbConnection.BeginTransaction(IsolationLevel);
                try
                {
                    AssignTransaction(created, ownsTransaction: true);
                }
                catch
                {
                    try { created.Rollback(); }
                    catch { /* Preserve binding failure. */ }
                    finally { created.Dispose(); }
                    throw;
                }
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ErrorCode = 1;
                ER.ResultMessage = ex.Message;
                ER.Exception = ex;
            }
            return ER;
        }

        public ExecutionResult CommitTransaction()
        {
            return CompleteTransaction(commit: true);
        }

        public ExecutionResult RollBackTransaction()
        {
            return CompleteTransaction(commit: false);
        }

        private Exception ClearCompletedTransaction()
        {
            // A transaction that committed (or failed to complete) must never be
            // reinstated on repository bindings. Continue clearing every repository
            // even when one setter throws.
            mDbTransaction = null;
            _ownsTransaction = false;
            Exception firstError = null;
            foreach (var viewModel in ViewModels.Values)
            {
                try
                {
                    if (viewModel?.Repository != null)
                        viewModel.Repository.DbTransaction = null;
                }
                catch (Exception ex)
                {
                    if (firstError == null)
                        firstError = ex;
                }
            }
            return firstError;
        }

        private ExecutionResult CompleteTransaction(bool commit)
        {
            var operation = commit ? "CommitTransaction" : "RollBackTransaction";
            var ER = new ExecutionResult($"{mClassName}.{operation}()");
            var transaction = mDbTransaction;
            var owned = _ownsTransaction;
            try
            {
                ThrowIfDisposed();
                if (transaction == null)
                    throw new InvalidOperationException("Nessuna transazione attiva.");
                if (!owned)
                    throw new InvalidOperationException(
                        "La transazione è stata fornita dal chiamante: commit e rollback spettano al proprietario.");

                if (commit)
                    transaction.Commit();
                else
                    transaction.Rollback();
            }
            catch (Exception ex)
            {
                ER.ResultCode = ExecutionResultCodes.Failed;
                ER.ErrorCode = 1;
                ER.ResultMessage = ex.Message;
                ER.Exception = ex;
            }
            finally
            {
                // Never complete or dispose a borrowed transaction.
                if (transaction != null && owned)
                {
                    var detachError = ClearCompletedTransaction();
                    if (detachError != null && ER.Success)
                    {
                        ER.ResultCode = ExecutionResultCodes.Failed;
                        ER.ErrorCode = 2;
                        ER.ResultMessage = detachError.Message;
                        ER.Exception = detachError;
                    }
                    try { transaction.Dispose(); }
                    catch (Exception ex)
                    {
                        if (ER.Success)
                        {
                            ER.ResultCode = ExecutionResultCodes.Failed;
                            ER.ErrorCode = 3;
                            ER.ResultMessage = ex.Message;
                            ER.Exception = ex;
                        }
                    }
                }
            }
            return ER;
        }

        /// <summary>
        /// Creates the database connection based on the provider.
        /// </summary>
        /// <param name="connectionString">The connection string.</param>
        /// <returns>An instance of <see cref="IDbConnection"/>.</returns>
        protected virtual IDbConnection CreateDbConnection(string connectionString)
        {
            switch (Provider)
            {
                case DatabaseProvider.SqlServer:
                    return new Microsoft.Data.SqlClient.SqlConnection(connectionString);
                case DatabaseProvider.MySql:
                    // Assumi che MySql.Data sia installato
                    // return new MySqlConnection(connectionString);
                    throw new NotImplementedException("MySQL provider not implemented. Install MySql.Data package.");
                case DatabaseProvider.PostgreSql:
                    // Assumi che Npgsql sia installato
                    // return new NpgsqlConnection(connectionString);
                    throw new NotImplementedException("PostgreSQL provider not implemented. Install Npgsql package.");
                case DatabaseProvider.Oracle:
                    // Assumi che Oracle.ManagedDataAccess sia installato
                    // return new OracleConnection(connectionString);
                    throw new NotImplementedException("Oracle provider not implemented. Install Oracle.ManagedDataAccess package.");
                case DatabaseProvider.Sqlite:
                    // Assumi che System.Data.SQLite sia installato
                    // return new SQLiteConnection(connectionString);
                    throw new NotImplementedException("SQLite provider not implemented. Install System.Data.SQLite package.");
                default:
                    throw new ArgumentException("Unsupported database provider.");
            }
        }
    }
}