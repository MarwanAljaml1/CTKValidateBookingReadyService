using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;

namespace CTKValidateBookingReadyService
{
    public class validateService : IPlugin
    {
        private const string ServiceTaskEntity = "msdyn_workorderservicetask";
        private const string ServiceTaskBookingField = "msdyn_booking";
        private const string ServiceTaskWorkOrderField = "msdyn_workorder";

        private const string BookingWorkOrderField = "msdyn_workorder";

        private const string WorkOrderSubstatusField = "msdyn_substatus";
        private const string BookingValidationField = "ctk_bookingvalidation";

        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var service = factory.CreateOrganizationService(null);
            var tracing = (ITracingService)serviceProvider.GetService(typeof(ITracingService));

            try
            {
                if (!string.Equals(context.PrimaryEntityName, ServiceTaskEntity, StringComparison.OrdinalIgnoreCase))
                    return;

                if (!string.Equals(context.MessageName, "Create", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(context.MessageName, "Delete", StringComparison.OrdinalIgnoreCase))
                    return;

                Entity serviceTaskData = GetServiceTaskData(context, service, tracing);
                if (serviceTaskData == null)
                    return;

                EntityReference workOrderRef = GetWorkOrderReference(serviceTaskData, service, tracing);
                if (workOrderRef == null)
                    return;

                string substatusName;
                bool bookingValidationEnabled = IsBookingValidationEnabled(service, workOrderRef, tracing, out substatusName);

                if (bookingValidationEnabled)
                {
                    string action = string.Equals(context.MessageName, "Delete", StringComparison.OrdinalIgnoreCase)
                        ? "delete"
                        : "create";

                    throw new InvalidPluginExecutionException(
                        $"You cannot {action} a Work Order Service Task because the Work Order Substatus is '{substatusName}'."
                    );
                }
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
            }
            catch (Exception ex)
            {
                tracing.Trace("validateService error: {0}", ex.ToString());
                throw new InvalidPluginExecutionException("An error occurred while validating the Work Order Substatus.");
            }
        }

        private static Entity GetServiceTaskData(
            IPluginExecutionContext context,
            IOrganizationService service,
            ITracingService tracing)
        {
            if (string.Equals(context.MessageName, "Create", StringComparison.OrdinalIgnoreCase))
            {
                if (context.InputParameters.Contains("Target") && context.InputParameters["Target"] is Entity target)
                {
                    return target;
                }

                return null;
            }

            if (string.Equals(context.MessageName, "Delete", StringComparison.OrdinalIgnoreCase))
            {
                if (context.InputParameters.Contains("Target") && context.InputParameters["Target"] is EntityReference targetRef)
                {
                    tracing.Trace("Delete detected. Retrieving existing service task record.");

                    return service.Retrieve(
                        targetRef.LogicalName,
                        targetRef.Id,
                        new ColumnSet(ServiceTaskBookingField, ServiceTaskWorkOrderField)
                    );
                }
            }

            return null;
        }

        private static EntityReference GetWorkOrderReference(
            Entity serviceTask,
            IOrganizationService service,
            ITracingService tracing)
        {
            EntityReference bookingRef = serviceTask.GetAttributeValue<EntityReference>(ServiceTaskBookingField);

            if (bookingRef != null)
            {
                tracing.Trace("Booking found on service task. Retrieving Work Order from Booking.");

                Entity booking = service.Retrieve(
                    bookingRef.LogicalName,
                    bookingRef.Id,
                    new ColumnSet(BookingWorkOrderField)
                );

                EntityReference workOrderFromBooking = booking.GetAttributeValue<EntityReference>(BookingWorkOrderField);

                if (workOrderFromBooking != null)
                {
                    tracing.Trace("Work Order found from Booking: {0}", workOrderFromBooking.Id);
                    return workOrderFromBooking;
                }
            }

            tracing.Trace("Booking is null or no Work Order on Booking. Retrieving Work Order directly from Service Task.");

            EntityReference directWorkOrder = serviceTask.GetAttributeValue<EntityReference>(ServiceTaskWorkOrderField);

            if (directWorkOrder != null)
            {
                tracing.Trace("Work Order found directly on Service Task: {0}", directWorkOrder.Id);
            }

            return directWorkOrder;
        }

        private static bool IsBookingValidationEnabled(
            IOrganizationService service,
            EntityReference workOrderRef,
            ITracingService tracing,
            out string substatusName)
        {
            substatusName = string.Empty;

            Entity workOrder = service.Retrieve(
                workOrderRef.LogicalName,
                workOrderRef.Id,
                new ColumnSet(WorkOrderSubstatusField)
            );

            EntityReference substatusRef = workOrder.GetAttributeValue<EntityReference>(WorkOrderSubstatusField);
            if (substatusRef == null)
            {
                tracing.Trace("Work Order has no Substatus.");
                return false;
            }

            Entity substatus = service.Retrieve(
                substatusRef.LogicalName,
                substatusRef.Id,
                new ColumnSet(BookingValidationField, "msdyn_name")
            );

            substatusName = substatus.GetAttributeValue<string>("msdyn_name") ?? string.Empty;

            bool bookingValidation = substatus.GetAttributeValue<bool?>(BookingValidationField) ?? false;

            tracing.Trace("Substatus Name: {0}", substatusName);
            tracing.Trace("Booking Validation on Substatus: {0}", bookingValidation);

            return bookingValidation;
        }
    }
}