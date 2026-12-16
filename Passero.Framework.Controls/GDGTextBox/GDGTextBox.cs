using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design.Serialization;
using System.Globalization;
using System.Linq;
using Wisej.Web;
using Passero.Framework.Base;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// TextBox con proiezione opzionale delle policy ACL del modello sulla UI.
    /// Le proprietà legacy restano disponibili come metadati, non come autorizzazione.
    /// </summary>
    [DefaultBindingProperty("Text")]
    public class GDGTextBox : Wisej.Web.TextBox
    {
        private List<string> _visibilityAllowedUsers = new List<string>();
        private List<string> _editabilityAllowedUsers = new List<string>();
        private bool _enableVisibilityCheck = false;
        private bool _enableEditabilityCheck = false;
        private string _businessObjectName = string.Empty;
        private string _businessSystemName = string.Empty;
        private GDGTextBoxSecurityBinding _securityBinding;

        /// <summary>
        /// Nome dell'oggetto di business associato al controllo
        /// </summary>
        [Category("Business Namespace")]
        [Description("Nome dell'oggetto di business associato al controllo")]
        public string BusinessObjectName
        {
            get { return _businessObjectName; }
            set { _businessObjectName = value ?? string.Empty; }
        }
        /// <summary>
        /// Nome del Business System associato al controllo
        /// </summary>
        [Category("Business Namespace")]
        [Description("Nome del Business System associato al controllo")]
        public string BusinessSystemName
        {
            get { return _businessSystemName; }
            set { _businessSystemName = value ?? string.Empty; }
            
        }



        /// <summary>
        /// Metadato legacy di visibilità; non costituisce una ACL
        /// </summary>
        [Category("Control Security")]
        [Description("Metadato legacy di visibilità; non costituisce una ACL")]
        [Editor("System.Windows.Forms.Design.StringCollectionEditor, System.Design", "System.Drawing.Design.UITypeEditor")]
        public List<string> VisibilityAllowedUsers
        {
            get { return _visibilityAllowedUsers; }
            set
            {
                _visibilityAllowedUsers = value ?? new List<string>();
                if (_enableVisibilityCheck)
                    ApplySecurityRules();
            }
        }

        /// <summary>
        /// Metadato legacy di editabilità; non costituisce una ACL
        /// </summary>
        [Category("Control Security")]
        [Description("Metadato legacy di editabilità; non costituisce una ACL")]
        [Editor("System.Windows.Forms.Design.StringCollectionEditor, System.Design", "System.Drawing.Design.UITypeEditor")]
        public List<string> EditabilityAllowedUsers
        {
            get { return _editabilityAllowedUsers; }
            set
            {
                _editabilityAllowedUsers = value ?? new List<string>();
                if (_enableEditabilityCheck)
                    ApplySecurityRules();
            }
        }

        /// <summary>
        /// Flag legacy di visibilità; non abilita né disabilita la policy associata
        /// </summary>
        [Category("Control Security")]
        [Description("Flag legacy di visibilità; non abilita né disabilita la policy associata")]
        [DefaultValue(false)]
        public bool EnableVisibilityCheck
        {
            get { return _enableVisibilityCheck; }
            set
            {
                _enableVisibilityCheck = value;
                ApplySecurityRules();
            }
        }

        /// <summary>
        /// Flag legacy di editabilità; non abilita né disabilita la policy associata
        /// </summary>
        [Category("Control Security")]
        [Description("Flag legacy di editabilità; non abilita né disabilita la policy associata")]
        [DefaultValue(false)]
        public bool EnableEditabilityCheck
        {
            get { return _enableEditabilityCheck; }
            set
            {
                _enableEditabilityCheck = value;
                ApplySecurityRules();
            }
        }

        /// <summary>
        /// Inizializza una nuova istanza della classe <see cref="GDGTextBox"/>
        /// </summary>
        public GDGTextBox()
        {
            // Inizializzazione dei valori predefiniti

        }

        /// <summary>
        /// Collega esplicitamente il controllo alla policy corrente del modello.
        /// Chiamare dal codice server della View, prima di esporre dati bindati.
        /// La policy governa Visible e ReadOnly; i flag e le liste legacy non
        /// possono concedere o revocare permessi ACL.
        /// </summary>
        /// <param name="policy">La stessa policy del repository/ViewModel.</param>
        /// <param name="propertyName">Proprietà pubblica del modello associata al controllo.</param>
        public void BindSecurityPolicy(ModelAuthorizationPolicy policy, string propertyName)
        {
            // Validate before replacing an existing binding.
            var binding = new GDGTextBoxSecurityBinding(policy, propertyName);
            _securityBinding = binding;
            ApplySecurityRules();
        }

        /// <summary>
        /// Rivaluta i permessi correnti senza memorizzare identità o decisioni.
        /// Senza BindSecurityPolicy conserva il comportamento storico (no-op).
        /// È una proiezione UI: il repository resta il confine di autorizzazione.
        /// </summary>
        public void ApplySecurityRules()
        {
            if (_securityBinding == null)
                return;

            var decision = _securityBinding.Evaluate();
            ReadOnly = !decision.CanEdit;
            Visible = decision.CanRead;
        }
    }
}
