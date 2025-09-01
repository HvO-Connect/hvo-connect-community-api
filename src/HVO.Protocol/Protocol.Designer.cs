namespace HVO.Protocol {
    using System;


    [global::System.CodeDom.Compiler.GeneratedCodeAttribute("System.Resources.Tools.StronglyTypedResourceBuilder", "4.0.0.0")]
    [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
    [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute()]
    internal class Protocol {

        private static global::System.Resources.ResourceManager resourceMan;

        private static global::System.Globalization.CultureInfo resourceCulture;

        [global::System.Diagnostics.CodeAnalysis.SuppressMessageAttribute("Microsoft.Performance", "CA1811:AvoidUncalledPrivateCode")]
        internal Protocol() {
        }


        [global::System.ComponentModel.EditorBrowsableAttribute(global::System.ComponentModel.EditorBrowsableState.Advanced)]
        internal static global::System.Resources.ResourceManager ResourceManager {
            get {
                if (object.ReferenceEquals(resourceMan, null)) {
                    global::System.Resources.ResourceManager temp = new global::System.Resources.ResourceManager("HVO.Protocol.Protocol", typeof(Protocol).Assembly);
                    resourceMan = temp;
                }
                return resourceMan;
            }
        }


        [global::System.ComponentModel.EditorBrowsableAttribute(global::System.ComponentModel.EditorBrowsableState.Advanced)]
        internal static global::System.Globalization.CultureInfo Culture {
            get {
                return resourceCulture;
            }
            set {
                resourceCulture = value;
            }
        }


        internal static string CHANGE_HISTORY {
            get {
                return ResourceManager.GetString("CHANGE_HISTORY", resourceCulture);
            }
        }

        internal static string CHANGED_BY {
            get {
                return ResourceManager.GetString("CHANGED_BY", resourceCulture);
            }
        }

        internal static string PROTOCOL_DATE {
            get {
                return ResourceManager.GetString("PROTOCOL_DATE", resourceCulture);
            }
        }

        internal static string PROTOCOL_ID {
            get {
                return ResourceManager.GetString("PROTOCOL_ID", resourceCulture);
            }
        }

        internal static string PROTOCOL_PAGE {
            get {
                return ResourceManager.GetString("PROTOCOL_PAGE", resourceCulture);
            }
        }

        internal static string PROTOCOL_STATE {
            get {
                return ResourceManager.GetString("PROTOCOL_STATE", resourceCulture);
            }
        }

        internal static string PROTOCOL_TIME {
            get {
                return ResourceManager.GetString("PROTOCOL_TIME", resourceCulture);
            }
        }

        internal static string STATE_APPROVED {
            get {
                return ResourceManager.GetString("STATE_APPROVED", resourceCulture);
            }
        }

        internal static string STATE_IN_APPROVAL {
            get {
                return ResourceManager.GetString("STATE_IN_APPROVAL", resourceCulture);
            }
        }

        internal static string STATE_NOT_APPROVED {
            get {
                return ResourceManager.GetString("STATE_NOT_APPROVED", resourceCulture);
            }
        }

        internal static string STATE_UNKNOWN {
            get {
                return ResourceManager.GetString("STATE_UNKNOWN", resourceCulture);
            }
        }
    }
}
