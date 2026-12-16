
using Microsoft.VisualBasic;
using Microsoft.VisualBasic.CompilerServices;
using Newtonsoft.Json;

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Dynamic;

namespace Passero.Framework
{
    /// <summary>
    /// 
    /// </summary>
    public class ReflectionHelper
    {
        public static Type GetDTOClassType(object viewModelInstance)
        {
            return viewModelInstance.GetType().GetGenericArguments()[0];
        }

        /// <summary>
        /// Compares the specified object1.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="Object1">The object1.</param>
        /// <param name="object2">The object2.</param>
        /// <returns></returns>
        public static bool Compare<T>(T Object1, T object2)
        {


            //return false if any of the object is false
            if (object.Equals(Object1, default(T)) || object.Equals(object2, default(T)))
            {
                return false;
            }
            //Get the type of the object
            Type type = typeof(T);

            //Loop through each properties inside class and get values for the property from both the objects and compare
            foreach (System.Reflection.PropertyInfo property in type.GetProperties())
            {


                if (property.Name != "ExtensionData")
                {
                    string Object1Value = Convert.ToString(property.GetValue(Object1));
                    string Object2Value = Convert.ToString(property.GetValue(object2));
                    if (Object1Value.Trim() != Object2Value.Trim())
                    {
                        return false;
                    }
                }

            }
            return true;
        }





        /// <summary>
        /// Calls the name of the by.
        /// </summary>
        /// <param name="ObjectRef">The object reference.</param>
        /// <param name="ProcName">Name of the proc.</param>
        /// <param name="UseCallType">Type of the use call.</param>
        /// <param name="Args">The arguments.</param>
        /// <returns></returns>
        public static object CallByNameVB(object ObjectRef, string ProcName, CallType UseCallType, params object[] Args)
        {

            return Microsoft.VisualBasic.Interaction.CallByName(ObjectRef, ProcName, UseCallType, Args);

        }

        /// <summary>
        /// Calls the name of the by.
        /// </summary>
        /// <param name="ObjectRef">The object reference.</param>
        /// <param name="ProcName">Name of the proc.</param>
        /// <param name="UseCallType">Type of the use call.</param>
        /// <returns></returns>
        public static object CallByNameVB(object ObjectRef, string ProcName, CallType UseCallType)
        {

            return Microsoft.VisualBasic.Interaction.CallByName(ObjectRef, ProcName, UseCallType);

        }


        // Cache metadata by the actual runtime Type, not its name or assembly
        // display name. ConditionalWeakTable also permits collectible types
        // and AssemblyLoadContexts to be unloaded; cached metadata is its value,
        // never a global strong key. No instance or argument value is cached.
        private static readonly ConditionalWeakTable<Type, ConcurrentDictionary<string, CachedMemberGroup>>
            _typeCache = new ConditionalWeakTable<Type, ConcurrentDictionary<string, CachedMemberGroup>>();

        private const BindingFlags CachedMemberFlags = BindingFlags.Public | BindingFlags.Instance |
            BindingFlags.Static | BindingFlags.FlattenHierarchy | BindingFlags.IgnoreCase;

        /// <summary>
        /// Legacy implementation of CallByName without caching.
        /// </summary>
        public static object CallByNameNC(object ObjectRef, string ProcName, CallType UseCallType, params object[] Args)
        {
            if (ObjectRef == null)
                throw new ArgumentNullException(nameof(ObjectRef));
            if (string.IsNullOrEmpty(ProcName))
                throw new ArgumentException("Procedure name cannot be null or empty", nameof(ProcName));

            return Microsoft.VisualBasic.Interaction.CallByName(ObjectRef, ProcName, UseCallType, Args);
        }

        /// <summary>
        /// Legacy implementation of CallByName without caching.
        /// </summary>
        public static object CallByNameNC(object ObjectRef, string ProcName, CallType UseCallType)
        {
            return CallByNameNC(ObjectRef, ProcName, UseCallType, null);
        }

        /// <summary>
        /// Calls the name of the by - Optimized version.
        /// </summary>
        /// <param name="ObjectRef">The object reference.</param>
        /// <param name="ProcName">Name of the proc.</param>
        /// <param name="UseCallType">Type of the use call.</param>
        /// <param name="Args">The arguments.</param>
        /// <returns></returns>
        public static object CallByName(object ObjectRef, string ProcName, CallType UseCallType, params object[] Args)
        {
            if (ObjectRef == null)
                throw new ArgumentNullException(nameof(ObjectRef));
            if (string.IsNullOrEmpty(ProcName))
                throw new ArgumentException("Procedure name cannot be null or empty", nameof(ProcName));
            //return Microsoft.VisualBasic.Interaction.CallByName(ObjectRef, ProcName, UseCallType, Args);
            return CallByNameOptimized(ObjectRef, ProcName, UseCallType, Args);
        }

        /// <summary>
        /// Calls the name of the by - Optimized version.
        /// </summary>
        /// <param name="ObjectRef">The object reference.</param>
        /// <param name="ProcName">Name of the proc.</param>
        /// <param name="UseCallType">Type of the use call.</param>
        /// <returns></returns>
        public static object CallByName(object ObjectRef, string ProcName, CallType UseCallType)
        {
            return CallByName(ObjectRef, ProcName, UseCallType, null);
        }

        /// <summary>
        /// Cache metadata for simple, unambiguous calls. Leave complex late
        /// binding to VB rather than implementing a second conversion binder.
        /// </summary>
        private static object CallByNameOptimized(object target, string memberName, CallType callType, params object[] args)
        {
            // Dynamic and COM dispatch can define member semantics that cannot
            // be inferred from the CLR metadata of the wrapper type.
            if (target is IDynamicMetaObjectProvider || Marshal.IsComObject(target))
                return Interaction.CallByName(target, memberName, callType, args);

            MethodInfo method = null;
            object[] actualArgs = args ?? Array.Empty<object>();
            try
            {
                var group = GetCachedMemberGroup(target.GetType(), memberName);
                if (group != null)
                    method = group.Select(memberName, callType, actualArgs);
            }
            catch (Exception ex) when (ex is AmbiguousMatchException || ex is TypeLoadException ||
                                       ex is NotSupportedException || ex is System.IO.FileNotFoundException ||
                                       ex is System.IO.FileLoadException)
            {
                // Metadata/binding only: no user operation has been invoked.
                // Preserve legacy resolution for types that cannot be inspected.
            }

            // The VB binder is selected BEFORE invocation. Its exceptions are
            // not caught here and the operation is never retried.
            if (method == null)
                return Interaction.CallByName(target, memberName, callType, args);

            try
            {
                return method.Invoke(target, actualArgs);
            }
            catch (TargetInvocationException ex)
            {
                // The user method/getter/setter already ran. Do not retry it,
                // even if its exception looks like a binding failure.
                if (ex.InnerException != null)
                    ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private static CachedMemberGroup GetCachedMemberGroup(Type type, string name)
        {
            var members = _typeCache.GetValue(type, _ =>
                new ConcurrentDictionary<string, CachedMemberGroup>(StringComparer.OrdinalIgnoreCase));
            if (members.TryGetValue(name, out var cached))
                return cached;

            // Cache positive metadata only. Arbitrary invalid names must not
            // grow an unbounded negative cache on a long-lived application type.
            var found = type.GetMember(name, CachedMemberFlags);
            if (found.Length == 0 ||
                found.Any(m => !string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)))
                return null; // do not cache wildcard/prefix lookups as member names

            return members.GetOrAdd(name, new CachedMemberGroup(found));
        }

        private sealed class CachedMemberGroup
        {
            private readonly string _name;
            private readonly MethodCandidate[] _methods;
            private readonly MethodCandidate _getter;
            private readonly MethodCandidate _setter;

            internal CachedMemberGroup(MemberInfo[] members)
            {
                _name = members[0].Name;

                // IgnoreCase is used for discovery so names differing only in
                // case cannot accidentally hide a candidate. The fast path is
                // restricted to exact spelling; VB resolves all other cases.
                if (members.Any(m => !string.Equals(m.Name, _name, StringComparison.Ordinal)))
                    return;

                if (members.Length == 1 && members[0] is PropertyInfo property)
                {
                    if (property.GetIndexParameters().Length != 0)
                        return; // indexed/default properties use the VB binder
                    _getter = MethodCandidate.TryCreate(property.GetGetMethod());
                    _setter = MethodCandidate.TryCreate(property.GetSetMethod());
                    return;
                }

                // Preserve VB shadowing, inherited overload rules, shared
                // members, fields, generic inference and optional/params/ByRef
                // semantics. Only a homogeneous simple method group is safe
                // for exact argument matching.
                if (members.Any(m => !(m is MethodInfo) || m.DeclaringType != members[0].DeclaringType))
                    return;

                var candidates = members.Cast<MethodInfo>().Select(MethodCandidate.TryCreate).ToArray();
                if (candidates.All(m => m != null))
                    _methods = candidates;
            }

            internal MethodInfo Select(string name, CallType callType, object[] args)
            {
                if (!string.Equals(name, _name, StringComparison.Ordinal))
                    return null;

                if (callType == CallType.Get)
                    return _getter != null && _getter.Matches(args, exactOnly: false) ? _getter.Method : null;

                if (callType == CallType.Let || callType == CallType.Set)
                    return _setter != null && _setter.Matches(args, exactOnly: false) ? _setter.Method : null;

                if (callType != CallType.Method || _methods == null)
                    return null;

                // An unambiguous single signature can use assignable reference
                // arguments without conversion. For overloads, accelerate only
                // one unique all-exact runtime type match; all other cases are
                // resolved by the original VB binder (not reflection order).
                if (_methods.Length == 1)
                    return _methods[0].Matches(args, exactOnly: false) ? _methods[0].Method : null;

                MethodInfo match = null;
                foreach (var candidate in _methods)
                {
                    if (!candidate.Matches(args, exactOnly: true))
                        continue;
                    if (match != null)
                        return null;
                    match = candidate.Method;
                }
                return match;
            }
        }

        private sealed class MethodCandidate
        {
            internal MethodInfo Method { get; }
            private readonly Type[] _parameterTypes;

            private MethodCandidate(MethodInfo method, ParameterInfo[] parameters)
            {
                Method = method;
                _parameterTypes = parameters.Select(p => p.ParameterType).ToArray();
            }

            internal static MethodCandidate TryCreate(MethodInfo method)
            {
                if (method == null || !method.IsPublic || method.IsStatic ||
                    method.IsGenericMethod || method.ContainsGenericParameters ||
                    method.ReturnType.IsByRef || method.ReturnType.IsPointer ||
                    (method.CallingConvention & CallingConventions.VarArgs) != 0)
                    return null;

                var parameters = method.GetParameters();
                if (parameters.Any(p => p.IsOptional || p.IsOut || p.ParameterType.IsByRef ||
                    p.ParameterType.IsPointer || p.IsDefined(typeof(ParamArrayAttribute), false)))
                    return null;

                return new MethodCandidate(method, parameters);
            }

            internal bool Matches(object[] args, bool exactOnly)
            {
                if (args.Length != _parameterTypes.Length)
                    return false;

                for (int i = 0; i < args.Length; i++)
                {
                    var value = args[i];
                    // Nothing, Missing, conversions and nullable/ByRef binding
                    // are delegated to VB. Never cache a result by argument count.
                    if (value == null || ReferenceEquals(value, Type.Missing))
                        return false;
                    var expected = _parameterTypes[i];
                    var actual = value.GetType();
                    if (expected == actual)
                        continue;
                    if (exactOnly || expected.IsValueType || !expected.IsAssignableFrom(actual))
                        return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Gets the type of the list.
        /// </summary>
        /// <param name="List">The list.</param>
        /// <returns></returns>
        /// <exception cref="System.ArgumentException">Type must be List<>, but was " + type.FullName - List</exception>
        public static Type GetListType(object List)
        {
            if (List == null)
                return null;

            var type = List.GetType();

            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(List<>))
                throw new ArgumentException("Type must be List<>, but was " + type.FullName, "List");

            return type.GetGenericArguments()[0];
        }


        /// <summary>
        /// Gets the type of the binding list of.
        /// </summary>
        /// <param name="t">The t.</param>
        /// <returns></returns>
        public static IBindingList GetBindingListOfType(Type t)
        {
            Type listType = typeof(BindingList<>);
            Type constructedListType = listType.MakeGenericType(t);
            object instance = Activator.CreateInstance(constructedListType);
            return (IBindingList)instance;
        }

        /// <summary>
        /// Gets the type of the list of.
        /// </summary>
        /// <param name="t">The t.</param>
        /// <returns></returns>
        public static IList GetListOfType(Type t)
        {
            Type listType = typeof(List<>);
            Type constructedListType = listType.MakeGenericType(t);
            object instance = Activator.CreateInstance(constructedListType);
            return (IList)instance;
        }


        /// <summary>
        /// Determines whether [is binding list] [the specified list].
        /// </summary>
        /// <param name="List">The list.</param>
        /// <returns>
        ///   <c>true</c> if [is binding list] [the specified list]; otherwise, <c>false</c>.
        /// </returns>
        public static bool IsBindingList(object List)
        {
            if (List == null)
                return default(Boolean);

            var type = List.GetType();

            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(BindingList<>))
                return false;

            return true;
        }
        /// <summary>
        /// Determines whether the specified list is list.
        /// </summary>
        /// <param name="List">The list.</param>
        /// <returns>
        ///   <c>true</c> if the specified list is list; otherwise, <c>false</c>.
        /// </returns>
        public static bool IsList(object List)
        {
            if (List == null)
                return default(Boolean);

            var type = List.GetType();

            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(List<>))
                return false;

            return true;
        }
        /// <summary>
        /// Converts the binding list to list.
        /// </summary>
        /// <param name="objContainingBindingList">The object containing binding list.</param>
        /// <param name="T">The t.</param>
        /// <returns></returns>
        public static object ConvertBindingListToList(object objContainingBindingList, Type T)
        {
            // Create a new List<object> and add elements from BindingList
            var newList = GetListOfType(T);
            foreach (var item in (IEnumerable)objContainingBindingList)
            {
                newList.Add(item);
            }
            // Return the List<object> as an object
            return newList;
        }



        /// <summary>
        /// Creates the class instance from assembly.
        /// </summary>
        /// <param name="AssemblyName">Name of the assembly.</param>
        /// <param name="ClassName">Name of the class.</param>
        /// <returns></returns>
        public static object CreateClassInstanceFromAssembly(string AssemblyName, string ClassName)
        {
            Assembly assembly = Assembly.LoadFrom(AssemblyName);

            // Walk through each type in the assembly looking for our class
            foreach (Type type in assembly.GetTypes())
            {
                if (type.IsClass == true)
                {
                    if (type.FullName.EndsWith("." + ClassName))
                    {
                        // create an instance of the object
                        object ClassObj = Activator.CreateInstance(type);
                        return ClassObj;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Clones the specified source.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="source">The source.</param>
        /// <returns></returns>
        public static T Clone<T>(T source)
        {
            if (ReferenceEquals(source, null))
                return default;
            T newObject = Conversions.ToGenericParameter<T>(Activator.CreateInstance(source.GetType()));
            var deserializeSettings = new JsonSerializerSettings()
            {
                ObjectCreationHandling = ObjectCreationHandling.Replace
                //, ReferenceLoopHandling = ReferenceLoopHandling.Ignore
                //, PreserveReferencesHandling = PreserveReferencesHandling.All 
            };


            return JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(source), deserializeSettings);
        }

        /// <summary>
        /// Gets the name of the property.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="propertyName">Name of the property.</param>
        /// <returns></returns>
        public static string GetPropertyName<T>(string propertyName)
        {
            var propertyInfo = typeof(T).GetProperty(propertyName);
            return propertyInfo.Name;
        }

        /// <summary>
        /// Gets the property value.
        /// </summary>
        /// <param name="Object">The object.</param>
        /// <param name="PropertyName">Name of the property.</param>
        /// <returns></returns>
        public static object GetPropertyValue(object Object, string PropertyName)
        {
            //because of "?." will return null if property not found
            return Object.GetType().GetProperty(PropertyName)?.GetValue(Object, null);
        }

        /// <summary>
        /// Gets the property value.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="Object">The object.</param>
        /// <param name="PropertyName">Name of the property.</param>
        /// <returns></returns>
        public static object GetPropertyValue<T>(T Object, string PropertyName)
        {
            //because of "?." will return null if property not found
            return Object.GetType().GetProperty(PropertyName)?.GetValue(Object, null);
        }

        /// <summary>
        /// Gets the type of the property.
        /// </summary>
        /// <param name="Object">The object.</param>
        /// <param name="PropertyName">Name of the property.</param>
        /// <returns></returns>
        public static object GetPropertyType(object Object, string PropertyName)
        {
            //because of "?." will return null if property not found
            return Object.GetType().GetProperty(PropertyName)?.PropertyType;
        }

        /// <summary>
        /// Sets the property value.
        /// </summary>
        /// <param name="Object">The object.</param>
        /// <param name="PropertyName">Name of the property.</param>
        /// <param name="PropertyValue">The property value.</param>
        public static void SetPropertyValue(ref object Object, string PropertyName, object PropertyValue)
        {
            //because of "?." will return null if property not found
            Object.GetType().GetProperty(PropertyName)?.SetValue(Object, PropertyValue);
        }

        /// <summary>
        /// Sets the property value.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="Object">The object.</param>
        /// <param name="PropertyName">Name of the property.</param>
        /// <param name="PropertyValue">The property value.</param>
        public static void SetPropertyValue<T>(ref T Object, string PropertyName, object PropertyValue)
        {
            if (Object is null)
                return;

            //because of "?." will return null if property not found
            Object.GetType().GetProperty(PropertyName)?.SetValue(Object, PropertyValue);
        }

        /// <summary>
        /// Allows late bound invocation of
        /// properties and methods.
        /// </summary>
        /// <param name="target">Object implementing the property or method.</param>
        /// <param name="methodName">Name of the property or method.</param>
        /// <param name="callType">Specifies how to invoke the property or method.</param>
        /// <param name="args">List of arguments to pass to the method.</param>
        /// <returns>
        /// The result of the property or method invocation.
        /// </returns>
        public static object _CallByName(object target, string methodName, CallType callType, params object[] args)
        {
            switch (callType)
            {
                case CallType.Get:
                    {
                        PropertyInfo p = target.GetType().GetProperty(methodName);
                        return p.GetValue(target, args);
                    }
                case CallType.Let:
                case CallType.Set:
                    {
                        PropertyInfo p = target.GetType().GetProperty(methodName);
                        p.SetValue(target, args[0], null);
                        return null;
                    }
                case CallType.Method:
                    {
                        MethodInfo m = target.GetType().GetMethod(methodName);
                        return m.Invoke(target, args);
                    }
            }
            return null;
        }


        /// <summary>
        /// Invokes the method2.
        /// </summary>
        /// <param name="RefObject">The reference object.</param>
        /// <param name="MethodName">Name of the method.</param>
        /// <param name="MethodParameters">The method parameters.</param>
        /// <returns></returns>
        public static object InvokeMethod2(ref object RefObject, string MethodName, params object[] MethodParameters)
        {

            if (RefObject is null)
                return null;
            object result = new object();
            Type type = RefObject.GetType();
            MethodInfo methodInfo = type.GetMethod(MethodName);
            if (methodInfo != null)
            {
                ParameterInfo[] parameters = methodInfo.GetParameters();
                //object classInstance = RefObject;// Activator.CreateInstance(type, null);

                if (parameters.Length == 0)
                {
                    result = methodInfo.Invoke(RefObject, null);
                }
                else
                {
                    object[] parametersArray = MethodParameters;

                    // The invoke does NOT work;
                    // it throws "Object does not match target type"
                    try
                    {
                        result = methodInfo.Invoke(RefObject, parametersArray);
                    }
                    catch (Exception)
                    {

                        throw;
                    }


                }
            }
            return result;
        }


        /// <summary>
        /// Invokes the name of the method by.
        /// </summary>
        /// <param name="Object">The object.</param>
        /// <param name="MethodName">Name of the method.</param>
        /// <param name="MethodParameters">The method parameters.</param>
        /// <returns></returns>
        public static object InvokeMethodByName(ref object Object, string MethodName, params object[] MethodParameters)
        {
            return Interaction.CallByName(Object, MethodName, CallType.Method, MethodParameters);
        }

        /// <summary>
        /// Invokes the name of the method by.
        /// </summary>
        /// <param name="Object">The object.</param>
        /// <param name="MethodName">Name of the method.</param>
        /// <returns></returns>
        public static object InvokeMethodByName(ref object Object, string MethodName)
        {
            return Interaction.CallByName(Object, MethodName, CallType.Method);
        }

        /// <summary>
        /// Invokes the name of the method by.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="Object">The object.</param>
        /// <param name="MethodName">Name of the method.</param>
        /// <param name="MethodParameters">The method parameters.</param>
        /// <returns></returns>
        public static object InvokeMethodByName<T>(ref T Object, string MethodName, params object[] MethodParameters)
        {
            return Interaction.CallByName(Object, MethodName, CallType.Method, MethodParameters);
        }

        /// <summary>
        /// Invokes the name of the method by.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="Object">The object.</param>
        /// <param name="MethodName">Name of the method.</param>
        /// <returns></returns>
        public static object InvokeMethodByName<T>(ref T Object, string MethodName)
        {
            return Interaction.CallByName(Object, MethodName, CallType.Method);
        }

    }

}
